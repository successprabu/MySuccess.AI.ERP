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
                try
                {
                    var ledgers = FinanceReader.ParseLedgers(await reader.FetchAsync(company,from,to,"Ledger",stop));
                    failure = "Voucher";
                    var vouchers = FinanceReader.ParseVouchers(await reader.FetchAsync(company,from,to,"Voucher",stop));
                    Bill[]? bills = null;
                    try { bills = FinanceReader.ParseBills(await reader.FetchAsync(company,from,to,"Bill",stop)); }
                    catch (Exception) when (!stop.IsCancellationRequested)
                    {
                        log.LogWarning("Bill report unavailable. No balances inferred.");
                    }
                    book = new(company,from,to,ledgers.ToArray(),vouchers.ToArray(),bills);
                    failure = null;
                }
                catch (Exception e) when (!stop.IsCancellationRequested)
                {
                    if (e is HttpRequestException or TaskCanceledException) failure = "Offline";
                }
                var payload = new FinancePush(Guid.NewGuid(),company,stamp,book,failure);
                using var reply = await api.PostAsJsonAsync("/api/accounting/v1/finance",payload,stop);
                reply.EnsureSuccessStatusCode();
                if (book == null) throw new InvalidDataException();
                failures = 0;
                next = DateTimeOffset.UtcNow.AddMinutes(5);
                log.LogInformation("Finance snapshot accepted. {Ledgers} ledgers and {Vouchers} vouchers.",
                    book.Ledgers.Length, book.Vouchers.Length);
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                failures = Math.Min(5,failures+1);
                next = DateTimeOffset.UtcNow.AddSeconds(Math.Min(300,15 << failures));
                log.LogWarning("Finance sync failed ({Reason}). Retry at {Next}.",e.GetType().Name,next);
            }
        } while (await timer.WaitForNextTickAsync(stop));
    }
}
