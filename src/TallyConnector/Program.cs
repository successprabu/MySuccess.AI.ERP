using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddHostedService<OfflineWorker>();
await builder.Build().RunAsync();

sealed class OfflineWorker(ILogger<OfflineWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        log.LogInformation("Tally adapter offline. No data read or sent.");
        await Task.Delay(Timeout.Infinite, stoppingToken);
    }
}
