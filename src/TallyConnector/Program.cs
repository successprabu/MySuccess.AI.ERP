using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MySuccess.Domain;

var builder = Host.CreateApplicationBuilder(args);
if (args.Contains("--azure-test=true"))
{
    try { await AzureTest.Configure(builder.Configuration); }
    catch (Exception e)
    {
        Console.Error.WriteLine(e is InvalidOperationException ? e.Message :
            "Could not verify the ERP connection. Check your internet connection and the key in Tally sync.");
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

        async Task<TallyRow[]> Export(bool customers)
        {
            using var reply = await source.PostAsync(tally,
                new StringContent(TallyXml.MasterRequest(company, customers), Encoding.UTF8, "text/xml"), stop);
            reply.EnsureSuccessStatusCode();
            return TallyXml.ReadMasters(await reply.Content.ReadAsStringAsync(stop), customers,
                DateOnly.FromDateTime(DateTime.UtcNow.AddMinutes(330)));
        }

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
                    var items = await Export(false);
                    var customers = await Export(true);
                    attempt = new(company, run, new(company, started, items, customers), null);
                    log.LogInformation("Read {Products} products and {Customers} customers.", items.Length, customers.Length);
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    attempt = new(company, run, null, ex is HttpRequestException or TaskCanceledException ? "Offline" : "Invalid");
                    log.LogWarning("Tally read failed ({Reason}). Keeping previous data.", attempt.Failure);
                }
                if (preview)
                {
                    log.LogInformation("Preview completed locally. Nothing uploaded.");
                    Environment.ExitCode = attempt.Batch == null ? 1 : 0;
                    lifetime.StopApplication();
                    return;
                }
                for (var retry = 0; ; retry++)
                {
                    try
                    {
                        using var response = await api.PostAsJsonAsync("/api/accounting/v1/sync", attempt, stop);
                        response.EnsureSuccessStatusCode();
                        break;
                    }
                    catch (HttpRequestException ex) when (retry < 2 && (ex.StatusCode == null || (int)ex.StatusCode >= 500))
                    {
                        await Task.Delay(TimeSpan.FromSeconds(2 << retry), stop);
                    }
                }
                if (attempt.Batch == null) throw new InvalidDataException();
                failures = 0;
                next = DateTimeOffset.UtcNow + interval;
                log.LogInformation("ERP accepted sync {Run}.", run);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                failures = Math.Min(5, failures + 1);
                next = DateTimeOffset.UtcNow.AddSeconds(Math.Min(interval.TotalSeconds, 15 << failures));
                log.LogWarning("Sync unsuccessful ({Reason}). Retry at {Next}.", ex.GetType().Name, next);
            }
            finally
            {
                if (!stop.IsCancellationRequested && !preview) await Task.Delay(TimeSpan.FromSeconds(15), stop);
            }
        } while (!stop.IsCancellationRequested);
    }

    string Required(string name) => config[name] is { Length: > 0 } s ? s.Trim() : throw new InvalidOperationException($"Set {name}.");
}
