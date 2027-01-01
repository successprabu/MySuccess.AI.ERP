using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MySuccess.Domain;

Console.WriteLine("MySuccess Tally Connector | 4.5.0 | Incremental sync");
if (args.Contains("--check-erp=true"))
{
    try { await AzureTest.Probe(); }
    catch (Exception e) { Console.Error.WriteLine(AzureTest.Explain(e)); Environment.ExitCode = 1; }
    return;
}
var service = args.Contains("--service=true");
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings {
    Args = args, ContentRootPath = service ? AppContext.BaseDirectory : Directory.GetCurrentDirectory()
});
if (service)
{
    if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
    builder.Services.AddWindowsService(o => o.ServiceName = "MySuccessTally");
    ServiceSetup.Load(builder.Configuration);
    // The installer verifies SCM startup and DPAPI access without starting either worker.
    if (args.Contains("--offline-test=true"))
    {
        await builder.Build().RunAsync();
        return;
    }
    builder.Services.AddHostedService<VerifyService>();
}
if (args.Contains("--enroll=true"))
{
    if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
    try
    {
        await AzureTest.Configure(builder.Configuration,false);
        ServiceSetup.Enroll(builder.Configuration);
    }
    catch (Exception e) { Console.Error.WriteLine(AzureTest.Explain(e)); Environment.ExitCode = 1; }
    return;
}
var checkKey = args.Contains("--check-key=true");
if (checkKey)
{
    try { await AzureTest.Configure(builder.Configuration, true); }
    catch (Exception e) { Console.Error.WriteLine(AzureTest.Explain(e)); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--check-masters=true"))
{
    builder.Configuration["Tally:Enabled"] = "true";
    builder.Configuration["Tally:Preview"] = "true";
    builder.Configuration["Tally:Company"] = "Bhrama Enterprises";
    builder.Configuration["Tally:Url"] = "http://127.0.0.1:9000";
}
else if (args.Contains("--azure-test=true"))
{
    try { await AzureTest.Configure(builder.Configuration, false); }
    catch (Exception e)
    {
        Console.Error.WriteLine(AzureTest.Explain(e));
        Environment.ExitCode = 1;
        return;
    }
}
builder.Services.AddHostedService<MasterSync>();
builder.Services.AddHostedService<FinanceSync>();
await builder.Build().RunAsync();

sealed class MasterSync(IConfiguration config, ILogger<MasterSync> log, IHostApplicationLifetime lifetime) : BackgroundService
{
    sealed record Poll(bool Requested);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await ServiceSetup.Wait(stop);
        if (!config.GetValue<bool>("Tally:Enabled"))
        {
            log.LogInformation("Tally disabled. No data was read.");
            lifetime.StopApplication();
            return;
        }
        var tally = new Uri(Required("Tally:Url"));
        if (!tally.IsLoopback || tally.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("Run the pilot on the Tally PC with a local URL.");
        var company = Required("Tally:Company");
        var preview = config.GetValue("Tally:Preview", true);
        using var source = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
            { Timeout = TimeSpan.FromSeconds(45), MaxResponseContentBufferSize = 16000000 };
        using var api = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            { Timeout = TimeSpan.FromSeconds(45) };
        if (!preview)
        {
            var erp = new Uri(Required("Erp:Url"));
            if (!AzureTest.Allowed(config,erp))
                throw new InvalidOperationException("Use the approved ERP test endpoint or loopback.");
            var key = Required("Erp:ApiKey");
            if (key.Length < 32) throw new InvalidOperationException("Invalid connector key.");
            api.BaseAddress = erp;
            api.DefaultRequestHeaders.Add("X-Connector-Key", key);
        }

        async Task<TallyRow[]> Export(bool customers, bool retryBalance = false)
        {
            using var reply = await source.PostAsync(tally,
                new StringContent(TallyXml.MasterRequest(company, customers, retryBalance), Encoding.UTF8, "text/xml"), stop);
            reply.EnsureSuccessStatusCode();
            return TallyXml.ReadMasters(await reply.Content.ReadAsStringAsync(stop), customers,
                DateOnly.FromDateTime(DateTime.UtcNow.AddMinutes(330)), retryBalance, stageUnknown: !customers);
        }

        async Task<TallyRow[]?> CheckExport(bool customers)
        {
            var label = customers ? "Customers" : "Stock";
            try
            {
                var rows = await Export(customers);
                if (!customers && rows.Any(r => r.BalanceMissing))
                {
                    log.LogInformation("Stock balances missing. Rechecking the full collection.");
                    var retry = await Export(false, true);
                    if (!rows.Select(r => (r.Key, r.Name, r.Unit)).ToHashSet()
                        .SetEquals(retry.Select(r => (r.Key, r.Name, r.Unit))))
                        throw new InvalidDataException("Stock identities changed during retry.");
                    rows = retry;
                }
                var held = rows.Count(r => r.BalanceMissing);
                if (held == rows.Length && held > 0)
                {
                    log.LogWarning("All stock quantities unknown. Snapshot blocked.");
                    throw new InvalidDataException("No verified stock balances.");
                }
                if (held > 0)
                    log.LogWarning("Master check Stock: {Total} items, {Known} verified quantities, {Unknown} unknown. Review in Tally sync.", rows.Length, rows.Length - held, held);
                else log.LogInformation("Master check {Label}: {Count} rows OK", label, rows.Length);
                if (!customers)
                {
                    var missing = rows.Count(r => r.Rate == null);
                    if (missing > 0)
                        log.LogInformation("Price review: {Count} stock items have no verified standard price. Admin review required.", missing);
                }
                return rows;
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                var reason = ex.Data["MasterCheck"] as string ?? (ex is System.Xml.XmlException xml
                    ? $"XML error line {xml.LineNumber}, column {xml.LinePosition}" : ex.GetType().Name);
                log.LogWarning("Master check {Label}: {Reason}", label, reason);
                if (preview) return null;
                throw;
            }
        }
        if (preview)
        {
            var products = await CheckExport(false);
            var buyers = await CheckExport(true);
            log.LogInformation("Preview completed locally. Nothing uploaded.");
            Environment.ExitCode = products == null || buyers == null ? 1 : 0;
            lifetime.StopApplication();
            return;
        }

        var cursor = new SyncCursor(config,"masters",log);
        var interval = TimeSpan.FromMinutes(Math.Clamp(config.GetValue("Tally:Minutes", 15), 1, 1440));
        var next = DateTimeOffset.MinValue;
        var failures = 0;
        do
        {
            try
            {
                if (DateTimeOffset.UtcNow < next && (await api.GetFromJsonAsync<Poll>("/api/accounting/v1/poll", stop))?.Requested != true)
                    continue;
                var run = Guid.NewGuid();
                var started = DateTimeOffset.UtcNow;
                TallyAttempt attempt;
                try
                {
                    var items = (await CheckExport(false))!;
                    var customers = (await CheckExport(true))!;
                    attempt = cursor.Prepare(new TallyAttempt(company, run, new(company, started, items, customers), null));
                    log.LogInformation("Read {Products} products and {Customers} customers.", items.Length, customers.Length);
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    attempt = new(company, run, null, ex is HttpRequestException or TaskCanceledException ? "Offline" : "Invalid");
                    log.LogWarning("Tally read failed ({Reason}). Keeping previous data.", attempt.Failure);
                }
                for (var retry = 0; ; retry++)
                {
                    try
                    {
                        using var response = await api.PostAsJsonAsync("/api/accounting/v1/sync", attempt, stop);
                        if (response.StatusCode == System.Net.HttpStatusCode.Conflict) cursor.Reset();
                        response.EnsureSuccessStatusCode();
                        break;
                    }
                    catch (HttpRequestException ex) when (retry < 2 && (ex.StatusCode == null || (int)ex.StatusCode >= 500))
                    {
                        await Task.Delay(TimeSpan.FromSeconds(2 << retry), stop);
                    }
                }
                if (attempt.Batch == null) throw new InvalidDataException();
                cursor.Commit(started);
                failures = 0;
                next = DateTimeOffset.UtcNow + interval;
                log.LogInformation("ERP accepted sync {Run}.", run);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                failures = Math.Min(5, failures + 1);
                next = DateTimeOffset.UtcNow.AddSeconds(Math.Min(interval.TotalSeconds, 15 << failures));
                log.LogWarning("Sync unsuccessful ({Reason}). Retry at {Next}.", ex is HttpRequestException ? AzureTest.Explain(ex) : ex.GetType().Name, next);
            }
            finally
            {
                if (!stop.IsCancellationRequested && !preview) await Task.Delay(TimeSpan.FromSeconds(15), stop);
            }
        } while (!stop.IsCancellationRequested);
    }

    string Required(string name) => config[name] is { Length: > 0 } s ? s.Trim() : throw new InvalidOperationException($"Set {name}.");
}
