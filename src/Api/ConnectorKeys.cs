using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace MySuccess.Api;

public static partial class TallyPilotRoutes
{
    private static bool Cloud(AccountingProfile config) => config.GetValue<bool>("Tally:CloudTest");
    private static IQueryable<TallyEntry> Keys(ErpDb db, Guid company, AccountingProfile config) =>
        db.TallyEntries.Where(x => x.CompanyId == company && x.Kind == "ConnectorKey" && x.SourceKey == config.Provider);

    private static async Task<bool> Paired(ErpDb db, Guid company, AccountingProfile config)
    {
        if (company == Guid.Empty || company != config.GetValue<Guid>("CompanyId") ||
            string.IsNullOrWhiteSpace(config["Tally:Company"])) return false;
        if (!Cloud(config)) return config["Tally:ApiKey"] is { Length: >= 32 };
        var cutoff = DateTime.UtcNow.AddDays(-30);
        return await Keys(db, company, config).AnyAsync(x => x.Stamp > cutoff && x.Payload != "");
    }

    private static async Task<bool> Authorized(HttpRequest request, AccountingProfile config, ErpDb db)
    {
        var company = config.GetValue<Guid>("CompanyId");
        var value = request.Headers["X-Connector-Key"].ToString();
        if (company == Guid.Empty || string.IsNullOrWhiteSpace(config["Tally:Company"]) || value.Length < 32)
            return false;
        if (!Cloud(config))
            return config["Tally:ApiKey"] is { Length: >= 32 } key && CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(value),Encoding.UTF8.GetBytes(key));
        if (value.Length != 64) return false;
        var row = await Keys(db,company,config).AsNoTracking().SingleOrDefaultAsync();
        return row != null && row.Payload.Length == 64 && row.Stamp > DateTime.UtcNow.AddDays(-30)
            && CryptographicOperations.FixedTimeEquals(Convert.FromHexString(row.Payload), SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }

    private static void MapKeys(IEndpointRouteBuilder app, RouteGroupBuilder admin)
    {
        admin.MapPost("/key", (bool revoke, ClaimsPrincipal user, HttpResponse response, ErpDb db, AccountingProfile config) =>
            Atomic(db, async () =>
            {
                response.Headers.CacheControl = "no-store";
                var company = user.CompanyId();
                if (!Cloud(config) || company == Guid.Empty || config.GetValue<Guid>("CompanyId") != company)
                    return Results.Forbid();
                var row = await Keys(db,company,config).SingleOrDefaultAsync();
                if (row == null) db.Add(row = new TallyEntry { CompanyId = company, Kind = "ConnectorKey", SourceKey = config.Provider, Payload = "" });
                var secret = revoke ? null : Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                row.Payload = secret == null ? "" : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
                row.Stamp = DateTime.UtcNow;
                row.Accepted = user.FindFirstValue(ClaimTypes.NameIdentifier);
                return Results.Ok(new { key = secret });
            }));
        app.MapGet("/api/tally/connection", async Task<IResult> (HttpRequest req, ErpDb db, AccountingProfile config) =>
        {
            if (!Cloud(config) || !await Authorized(req,config,db)) return Results.Unauthorized();
            return Results.Ok(new { incremental = true, provider = config.Provider, company = config["Tally:Company"], from = config["Tally:From"], to = config["Tally:To"] });
        });
    }
}
