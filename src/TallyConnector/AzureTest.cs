using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;

internal static class AzureTest
{
    internal const string Origin = "https://mysuccesserpapi-hegbf4ckhqd0h0bq.southindia-01.azurewebsites.net";
    sealed record Destination(string Provider, string Company, string From, string To, bool Incremental);
    static bool verified;
    internal static bool Allowed(IConfiguration config, Uri target) =>
        (target.IsLoopback && target.Scheme is "http" or "https") ||
        (verified && target.AbsoluteUri == Origin + "/" && config["Erp:Url"] == Origin);

    private static HttpClient Client() => new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { BaseAddress = new Uri(Origin), Timeout = TimeSpan.FromSeconds(90), MaxResponseContentBufferSize = 65536 };

    internal static string Explain(Exception error) => error switch
    {
        InvalidOperationException => error.Message,
        HttpRequestException { StatusCode: { } status } => $"ERP HTTP {(int)status}. " + ((int)status switch
        {
            401 => "Connector key rejected. Check the selected company and latest active key in Tally sync.",
            403 => "Access denied. Check ERP access restrictions.",
            404 => "Connector route unavailable. Check the deployed API version.",
            429 => "Too many requests. Wait before retrying.",
            >= 500 => "ERP service unavailable. Check /health/ready and retry later.",
            _ => "Unexpected ERP response. Check the API."
        }),
        HttpRequestException http => $"ERP network error ({http.HttpRequestError}). Check DNS, HTTPS and the network connection.",
        OperationCanceledException => "ERP connection timed out. Retry after the API has started.",
        System.Text.Json.JsonException => "ERP returned an unexpected response format. Check the API version.",
        _ => $"ERP verification failed ({error.GetType().Name})."
    };

    internal static async Task Probe()
    {
        using var client = Client();
        using var ready = await client.GetAsync("/health/ready");
        Console.WriteLine($"ERP readiness HTTP {(int)ready.StatusCode}");
        ready.EnsureSuccessStatusCode();
        using var json = System.Text.Json.JsonDocument.Parse(await ready.Content.ReadAsStringAsync());
        if (!json.RootElement.TryGetProperty("database", out var state) || state.GetString() != "ready")
            throw new InvalidOperationException("ERP database is not ready.");
        using var route = await client.GetAsync("/api/accounting/v1/connection");
        Console.WriteLine($"ERP connector without key HTTP {(int)route.StatusCode} (expected 401)");
        if (route.StatusCode != System.Net.HttpStatusCode.Unauthorized)
            throw new InvalidOperationException("Unexpected connector route response. Check ERP deployment.");
        Console.WriteLine("ERP database ready. Connector endpoint reachable. No key tested.");
    }

    internal static async Task Configure(ConfigurationManager config, bool checkOnly)
    {
        Console.WriteLine("MySuccess ERP | Azure test connector | Bhrama Enterprises only");
        if (checkOnly) Console.WriteLine("Key verification only. No Tally access or data upload.");
        else Console.WriteLine("This sends stock, customers, ledgers, vouchers and available bill balances to the Azure ERP test database.");
        Console.WriteLine("Close all other Tally companies. Never use real client data with this test package.");
        var port = 9000;
        if (!checkOnly)
        {
            Console.Write("Type TEST to continue: ");
            if (Console.ReadLine()?.Trim() != "TEST") throw new InvalidOperationException("Cancelled. Nothing uploaded.");
            Console.Write("Local Tally port [9000]: ");
            var input = Console.ReadLine()?.Trim();
            if (!int.TryParse(string.IsNullOrEmpty(input) ? "9000" : input, out port) || port is < 1 or > 65535)
                throw new InvalidOperationException("Invalid Tally port.");
        }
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
        await Verify(key.ToString());
        if (checkOnly)
        {
            Console.WriteLine("ERP key accepted for Bhrama Enterprises. Nothing uploaded.");
            return;
        }
        Set(config,port,key.ToString());
        Console.WriteLine("Connected to Azure ERP. Open Tally sync and Tally finance. Ctrl+C stops the connector.");
    }

    internal static async Task Verify(string key, CancellationToken stop = default)
    {
        using var client = Client();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/accounting/v1/connection");
        request.Headers.Add("X-Connector-Key", key);
        using var response = await client.SendAsync(request, stop);
        response.EnsureSuccessStatusCode();
        var destination = await response.Content.ReadFromJsonAsync<Destination>(stop);
        if (destination is not { Incremental: true, Provider: "tally", Company: "Bhrama Enterprises", From: "2025-04-01", To: "2026-03-31" })
            throw new InvalidOperationException("Check ERP version, provider, company and period. No upload.");
        verified = true;
    }

    internal static void Set(ConfigurationManager config,int port,string key)
    {
        config["Tally:Company"] = "Bhrama Enterprises";
        config["Tally:Url"] = $"http://127.0.0.1:{port}";
        config["Tally:Enabled"] = "true";
        config["Tally:Finance"] = "true";
        config["Tally:Preview"] = "false";
        config["Tally:From"] = "2025-04-01";
        config["Tally:To"] = "2026-03-31";
        config["Tally:Minutes"] = "5";
        config["Erp:Url"] = Origin;
        config["Erp:ApiKey"] = key;
    }
}
