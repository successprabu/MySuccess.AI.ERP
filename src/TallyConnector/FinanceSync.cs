using MySuccess.Domain;
using System.Globalization;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MySuccess.Domain.Finance;

sealed class FinanceSync(IConfiguration config, ILogger<FinanceSync> log) : BackgroundService
{
    sealed record Poll(bool Requested);
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await ServiceSetup.Wait(stop);
        if (!config.GetValue<bool>("Tally:Enabled") || !config.GetValue<bool>("Tally:Finance") ||
            config.GetValue("Tally:Preview",true)) return;
        var company = config["Tally:Company"]!.Trim();
        var from = DateOnly.ParseExact(config["Tally:From"]!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var to = DateOnly.ParseExact(config["Tally:To"]!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var source = new Uri(config["Tally:Url"]!);
        var target = new Uri(config["Erp:Url"]!);
        if (!source.IsLoopback || !AzureTest.Allowed(config,target) || source.Scheme is not ("http" or "https") ||
            target.Scheme is not ("http" or "https") || config["Erp:ApiKey"] is not {Length: >=32})
            throw new InvalidOperationException("Finance pilot requires the approved test API and a local Tally source.");
        using var tally = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
            { BaseAddress = source, Timeout = TimeSpan.FromSeconds(90), MaxResponseContentBufferSize = 16000000 };
        using var api = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
            { BaseAddress = target, Timeout = TimeSpan.FromSeconds(60) };
        api.DefaultRequestHeaders.Add("X-Connector-Key",config["Erp:ApiKey"]);
        var cursor = new SyncCursor(config,"finance",log);
        var reader = new FinanceReader(tally);
        var next = DateTimeOffset.MinValue;
        var failures = 0;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        do
        {
            try
            {
                if (DateTimeOffset.UtcNow < next &&
                    (await api.GetFromJsonAsync<Poll>("/api/accounting/v1/finance/poll",stop))?.Requested != true) continue;
                var stamp = DateTimeOffset.UtcNow;
                string? failure = "Ledger";
                FinanceBook? book = null;
                var unchanged = false;
                try
                {
                    var ledgers = FinanceReader.ParseLedgers(await reader.FetchAsync(company,from,to,"Ledger",stop));
                    failure = "Voucher";
                    var prior = cursor.Prior(stamp);
                    if (prior != null && prior.Versions.Length > 0)
                    {
                        try
                        {
                            var list = FinanceReader.ParseVouchers(await reader.FetchAsync(company,from,to,"VoucherIndex",stop));
                            unchanged = SyncIndex.VoucherVersions(list.ToArray()) == prior.Versions;
                        }
                        catch (Exception) when (!stop.IsCancellationRequested)
                        { log.LogInformation("Voucher index unavailable. Reading full voucher details."); }
                    }
                    Voucher[] vouchers = unchanged ? [] :
                        FinanceReader.ParseVouchers(await reader.FetchAsync(company,from,to,"Voucher",stop)).ToArray();
                    Bill[]? bills = null;
                    try { bills = FinanceReader.ParseBills(await reader.FetchAsync(company,from,to,"Bill",stop)); }
                    catch (Exception) when (!stop.IsCancellationRequested)
                    {
                        log.LogWarning("Bill report unavailable. No balances inferred.");
                    }
                    book = new(company,from,to,ledgers.ToArray(),vouchers,bills);
                    failure = null;
                }
                catch (Exception e) when (!stop.IsCancellationRequested)
                {
                    if (e is HttpRequestException or TaskCanceledException) failure = "Offline";
                }
                FinancePush payload;
                try { payload = cursor.Prepare(new FinancePush(Guid.NewGuid(),company,stamp,book,failure),unchanged); }
                catch (InvalidDataException)
                {
                    cursor.Reset();
                    book = null;
                    payload = new FinancePush(Guid.NewGuid(),company,stamp,null,"Invalid");
                }
                using var reply = await api.PostAsJsonAsync("/api/accounting/v1/finance",payload,stop);
                if (reply.StatusCode == System.Net.HttpStatusCode.Conflict) cursor.Reset();
                reply.EnsureSuccessStatusCode();
                if (book == null) throw new InvalidDataException();
                cursor.Commit(stamp);
                failures = 0;
                next = DateTimeOffset.UtcNow.AddMinutes(5);
                log.LogInformation("Finance sync accepted {Run}. Voucher details unchanged: {Skipped}.",payload.Run,unchanged);
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                failures = Math.Min(5,failures+1);
                next = DateTimeOffset.UtcNow.AddSeconds(Math.Min(300,15 << failures));
                log.LogWarning("Finance sync failed ({Reason}). Retry at {Next}.",e is HttpRequestException ? AzureTest.Explain(e) : e.GetType().Name,next);
            }
        } while (await timer.WaitForNextTickAsync(stop));
    }
}
