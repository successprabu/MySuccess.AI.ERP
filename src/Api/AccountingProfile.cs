using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace MySuccess.Api;

// Request-scoped. Exactly one active accounting source per ERP company.
public sealed class AccountingProfile(IConfiguration configuration)
{
    private readonly IConfiguration root = configuration;
    private IConfiguration settings = configuration;
    public string? this[string name] => settings[name];
    public T GetValue<T>(string name) => settings.GetValue<T>(name)!;
    public int GetValue(string name, int fallback) => settings.GetValue(name, fallback);
    public string Provider { get; private set; } = "tally";

    public async Task Resolve(HttpContext http, ErpDb db)
    {
        if (!root.GetValue<bool>("Tally:CloudTest")) return;
        var company = Guid.Empty;
        if (http.User.Identity?.IsAuthenticated == true)
            company = http.User.CompanyId();
        else if (http.Request.Headers["X-Connector-Key"].ToString() is { Length: 64 } key)
        {
            var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
            var cutoff = DateTime.UtcNow.AddDays(-30);
            var ids = await db.TallyEntries.AsNoTracking()
                .Where(x => x.Kind == "ConnectorKey" && x.Payload == digest && x.Stamp > cutoff)
                .Select(x => x.CompanyId).Take(2).ToListAsync(http.RequestAborted);
            if (ids.Count == 1) company = ids[0];
        }
        SelectCompany(company);
    }

    // Call only with a company obtained from validated claims or a scoped integration key.
    internal void SelectCompany(Guid company)
    {
        if (!root.GetValue<bool>("Tally:CloudTest")) return;
        if (company != Guid.Empty && company == root.GetValue<Guid>("CompanyId")) return;

        var source = root.GetSection($"Accounting:Sources:{company:N}");
        Provider = source["Provider"] ?? "";
        var enabled = company != Guid.Empty && Provider.Length is > 0 and <= 32 &&
            Provider.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') &&
            !string.IsNullOrWhiteSpace(source["Company"]);
        settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["CompanyId"] = (enabled ? company : Guid.Empty).ToString(),
            ["Tally:CloudTest"] = "true",
            ["Tally:Company"] = enabled ? source["Company"] : null,
            ["Tally:From"] = source["From"],
            ["Tally:To"] = source["To"],
            ["Tally:Finance"] = (enabled && source.GetValue<bool>("Finance")).ToString()
        }).Build();
    }
}
