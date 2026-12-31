using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MySuccess.Domain;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddHostedService<StockSync>();
await builder.Build().RunAsync();

/// <summary>Reads stock from a local Tally and pushes it to the ERP. Writes nothing to Tally.</summary>
sealed class StockSync(IConfiguration config, ILogger<StockSync> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!config.GetValue<bool>("Tally:Enabled"))
        {
            log.LogInformation("Tally adapter offline. No data read or sent.");
            await Task.Delay(Timeout.Infinite, stop);
            return;
        }
        var tally = new Uri(Required("Tally:Url"));
        var company = Required("Tally:Company");
        var erp = new Uri(Required("Erp:Url"));
        var key = Required("Erp:ApiKey");
        if (erp.Scheme != Uri.UriSchemeHttps && !erp.IsLoopback)
            throw new InvalidOperationException("Erp:Url must use HTTPS.");

        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            { Timeout = TimeSpan.FromMinutes(2) };
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, config.GetValue("Tally:Minutes", 15))));
        do
        {
            try
            {
                using var reply = await http.PostAsync(tally,
                    new StringContent(TallyXml.StockRequest(company), Encoding.UTF8, "text/xml"), stop);
                reply.EnsureSuccessStatusCode();
                var report = TallyXml.ParseStock(await reply.Content.ReadAsStringAsync(stop));
                if (report.Items.Count == 0)
                {
                    log.LogWarning("Tally returned no usable stock ({Skipped} skipped). Keeping the last sync.", report.Skipped);
                    continue;
                }
                using var push = new HttpRequestMessage(HttpMethod.Post, new Uri(erp, "/api/tally/stock"))
                    { Content = JsonContent.Create(new { items = report.Items }) };
                push.Headers.Add("X-Connector-Key", key);
                using var result = await http.SendAsync(push, stop);
                result.EnsureSuccessStatusCode();
                log.LogInformation("Synced {Count} stock items, skipped {Skipped}.", report.Items.Count, report.Skipped);
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                log.LogError(e, "Stock sync failed. The last good sync is unchanged.");
            }
        } while (await timer.WaitForNextTickAsync(stop));
    }

    private string Required(string name) =>
        config[name] is { Length: > 0 } value ? value : throw new InvalidOperationException($"Set {name}.");
}
