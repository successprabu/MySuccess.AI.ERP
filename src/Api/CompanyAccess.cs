using System.Security.Claims;

namespace MySuccess.Api;

// Each company belongs to exactly one client. Unlisted companies stand alone.
// Admins of the client's primary company can work in its other companies.
public static class CompanyAccess
{
    private record Company(Guid Id, string Name);
    private record Client(string Id, Guid Primary, Company[] Companies);

    public static void UseCompanyAccess(this WebApplication app, IConfiguration config)
    {
        var clients = config.GetSection("Clients").GetChildren().Select(section =>
            new Client(section.Key, section.GetValue<Guid>("Primary"),
                section.GetSection("Companies").GetChildren().Select(c =>
                    new Company(Guid.Parse(c.Key), c.Value ?? "")).ToArray())).ToArray();
        if (clients.Any(c => c.Primary == Guid.Empty || !c.Companies.Any(x => x.Id == c.Primary) ||
            c.Companies.Any(x => x.Id == Guid.Empty || string.IsNullOrWhiteSpace(x.Name))))
            throw new InvalidOperationException("Invalid client company configuration.");
        // Duplicate company assignments must prevent startup.
        var owners = clients.SelectMany(c => c.Companies.Select(x => (x.Id, Client: c)))
            .ToDictionary(pair => pair.Id, pair => pair.Client);

        app.Use(async (http, next) =>
        {
            var user = http.User;
            if (user.Identity?.IsAuthenticated == true)
            {
                http.Response.Headers.CacheControl = "private, no-store";
                var identity = (ClaimsIdentity)user.Identity;
                var home = user.CompanyId();
                var active = home;
                var requested = http.Request.Headers["X-Erp-Company"];
                owners.TryGetValue(home, out var client);
                Company[] allowed = client == null ? [new Company(home, "My company")] :
                    client.Primary == home && user.IsInRole(Roles.Admin) ? client.Companies :
                    client.Companies.Where(x => x.Id == home).ToArray();
                if (home == Guid.Empty || (requested.Count > 0 && !Guid.TryParse(requested.ToString(), out active)) ||
                    !allowed.Any(x => x.Id == active))
                {
                    http.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
                identity.RemoveClaim(identity.FindFirst("company")!);
                identity.AddClaim(new Claim("company", active.ToString()));
                identity.AddClaim(new Claim("client", client?.Id ?? home.ToString("N")));
                http.Items["companies"] = allowed;
            }
            await next();
        });
        app.MapGet("/api/auth/companies", (HttpContext http) =>
            Results.Ok(new { active = http.User.CompanyId(), companies = http.Items["companies"] }))
            .RequireAuthorization();
    }
}
