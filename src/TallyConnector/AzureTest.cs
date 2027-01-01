using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;

internal static class AzureTest
{
    const string Origin = "https://mysuccesserpapi-hegbf4ckhqd0h0bq.southindia-01.azurewebsites.net";
    sealed record Destination(string Provider, string Company, string From, string To);
    static bool verified;
    internal static bool Allowed(IConfiguration config, Uri target) =>
        (target.IsLoopback && target.Scheme is "http" or "https") ||
        (verified && target.AbsoluteUri == Origin + "/" && config["Erp:Url"] == Origin);

    internal static async Task Configure(ConfigurationManager config)
    {
        Console.WriteLine("MySuccess ERP | Azure test connector | Bhrama Enterprises only");
        Console.WriteLine("This sends stock, customers, ledgers, vouchers and available bill balances to the Azure ERP test database.");
        Console.WriteLine("Close all other Tally companies. Never use real client data with this test package.");
        Console.Write("Type TEST to continue: ");
        if (Console.ReadLine()?.Trim() != "TEST") throw new InvalidOperationException("Cancelled. Nothing uploaded.");
        Console.Write("Local Tally port [9000]: ");
        var input = Console.ReadLine()?.Trim();
        if (!int.TryParse(string.IsNullOrEmpty(input) ? "9000" : input, out var port) || port is < 1 or > 65535)
            throw new InvalidOperationException("Invalid Tally port.");
        Console.Write("Paste the 64-character key from Tally sync, then press Enter (hidden): ");
        var key = new System.Text.StringBuilder();
        while (true)
        {
            var k = Console.ReadKey(true);
            if (k.Key == ConsoleKey.Enter) break;
            if (k.Key == ConsoleKey.Backspace) { if (key.Length > 0) key.Length--; }
            else if (!char.IsControl(k.KeyChar) && key.Length < 65) key.Append(k.KeyChar);
        }
        Console.WriteLine();
        if (key.Length != 64 || !key.ToString().All(Uri.IsHexDigit))
            throw new InvalidOperationException("Invalid connector key format.");
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            { BaseAddress = new Uri(Origin), Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.Add("X-Connector-Key",key.ToString());
        var destination = await client.GetFromJsonAsync<Destination>("/api/accounting/v1/connection");
        if (destination is not { Provider: "tally", Company: "Bhrama Enterprises", From: "2025-04-01", To: "2026-03-31" })
            throw new InvalidOperationException("Unexpected destination. No upload.");
        verified = true;
        config["Tally:Company"] = destination.Company;
        config["Tally:Url"] = $"http://127.0.0.1:{port}";
        config["Tally:Enabled"] = "true";
        config["Tally:Finance"] = "true";
        config["Tally:Preview"] = "false";
        config["Tally:From"] = destination.From;
        config["Tally:To"] = destination.To;
        config["Tally:Minutes"] = "5";
        config["Erp:Url"] = Origin;
        config["Erp:ApiKey"] = key.ToString();
        Console.WriteLine("Connected to Azure ERP. Open Tally sync and Tally finance. Ctrl+C stops the connector.");
    }
}
