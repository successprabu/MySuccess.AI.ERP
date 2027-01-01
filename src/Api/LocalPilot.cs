using Microsoft.EntityFrameworkCore;
using System.Diagnostics;
using System.Security.Cryptography;

namespace MySuccess.Api;

// Explicit desktop mode. No inherited Azure SQL, bootstrap or ERP destination settings.
internal sealed class LocalPilot(string company, int port, string key, string setup)
{
    const string Origin = "http://127.0.0.1:5084";

    internal static LocalPilot Configure(WebApplicationBuilder builder)
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME") != null)
            throw new InvalidOperationException("This switch is for the Windows test PC only.");
        Console.WriteLine("Use a fictional test company only. Close other companies in Tally.");
        Console.Write("Exact Tally test company name: ");
        var company = Console.ReadLine()?.Trim();
        if (string.IsNullOrWhiteSpace(company) || company.Length > 200) throw new InvalidOperationException("Enter the company name.");
        Console.Write("Local Tally port [9000]: ");
        var raw = Console.ReadLine()?.Trim();
        var port = string.IsNullOrEmpty(raw) ? 9000 : int.Parse(raw);
        if (port is < 1 or > 65535 or 5084) throw new InvalidOperationException("Invalid port.");
        Console.Write("Financial year starting April [2025]: ");
        var yearInput = Console.ReadLine()?.Trim();
        var year = string.IsNullOrEmpty(yearInput) ? 2025 : int.Parse(yearInput);
        if (year is < 1900 or > 9998) throw new InvalidOperationException("Invalid year.");
        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var setup = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var suffix = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(company)))[..16];
        var config = builder.Configuration;
        config.Sources.Clear();
        config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Erp"] = $@"Server=(localdb)\MSSQLLocalDB;Database=MySuccessPilot_{suffix};Integrated Security=True;TrustServerCertificate=True",
            ["Tally:LocalPreview"] = "true", ["Tally:Finance"] = "true", ["Tally:From"] = $"{year}-04-01", ["Tally:To"] = $"{year+1}-03-31",
            ["Database:MigrateOnStartup"] = "true",
            ["CompanyId"] = "00000000-0000-0000-0000-000000000004",
            ["AllowedHosts"] = "127.0.0.1",
            ["Tally:Company"] = company, ["Tally:ApiKey"] = key, ["ERP_BOOTSTRAP_KEY"] = setup,
            ["Logging:LogLevel:Default"] = "Warning"
        });
        builder.WebHost.UseUrls(Origin);
        return new(company, port, key, setup);
    }

    internal void Start(WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ErpDb>();
        if (!db.Database.CanConnect() || db.Database.GetPendingMigrations().Any() || !db.Roles.Any())
        {
            Console.Error.WriteLine("Local database unavailable. Check SQL Server Express LocalDB and restart.");
            app.Lifetime.StopApplication();
            return;
        }
        Console.WriteLine($"Open {Origin}/index.html on this PC. Press Ctrl+C here to stop.");
        if (!db.Users.Any()) Console.WriteLine($"First administrator setup key (local test only): {setup}");
        var folder = Path.Combine(AppContext.BaseDirectory, "connector");
        var start = new ProcessStartInfo(Path.Combine(folder, "TallyConnector.exe"))
        {
            WorkingDirectory = folder, UseShellExecute = false
        };
        start.Environment["Tally__Finance"] = "true";
        start.Environment["Tally__From"] = app.Configuration["Tally:From"];
        start.Environment["Tally__To"] = app.Configuration["Tally:To"];
        start.Environment["Tally__Company"] = company;
        start.Environment["Tally__Enabled"] = "true";
        start.Environment["Tally__Preview"] = "false";
        start.Environment["Tally__Minutes"] = "5";
        start.Environment["Tally__Url"] = $"http://127.0.0.1:{port}";
        start.Environment["Erp__Url"] = Origin;
        start.Environment["Erp__ApiKey"] = key;
        var process = Process.Start(start) ?? throw new InvalidOperationException("Connector missing.");
        app.Lifetime.ApplicationStopping.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            process.Dispose();
        });
    }
}
