using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MySuccess.Domain;

namespace MySuccess.Api;

public record GeneralSettings(
    [StringLength(200)] string? Name = null,
    [StringLength(200), EmailAddress] string? Email = null,
    [StringLength(30)] string? Phone = null,
    [StringLength(15)] string? Gstin = null,
    [StringLength(1500)] string? Address = null,
    [StringLength(4000)] string? Terms = null,
    [StringLength(2000)] string? QuoteTerms = null,
    [StringLength(2000)] string? PurchaseTerms = null,
    [StringLength(2000)] string? SalesTerms = null,
    [StringLength(2000)] string? InvoiceTerms = null)
{
    public PartyDetails Seller => new(Name ?? "", Email, Phone, Gstin, Address);
    public string For(string kind) => string.Join("\n\n", new[] { Terms, kind switch {
        "Quote" => QuoteTerms, "PO" => PurchaseTerms, "SO" => SalesTerms, _ => InvoiceTerms
    }}.Where(x => !string.IsNullOrWhiteSpace(x)));
}

internal static class DocumentSettings
{
    internal static async Task<GeneralSettings> Get(ErpDb db, Guid company, AccountingProfile profile)
    {
        var rows = db.TallyEntries.AsNoTracking().Where(x => x.CompanyId == company);
        var payload = await rows.Where(x => x.Kind == "General" && x.SourceKey == "documents")
            .Select(x => x.Payload).SingleOrDefaultAsync();
        var settings = payload == null ? new GeneralSettings() : JsonSerializer.Deserialize<GeneralSettings>(payload)!;
        if (!string.IsNullOrWhiteSpace(settings.Name)) return settings;
        var name = await rows.Where(x => x.Kind == "State").Select(x => x.Accepted).FirstOrDefaultAsync();
        return settings with { Name = name ?? (profile.GetValue<Guid>("CompanyId") == company ? profile["Tally:Company"] : null) };
    }

    internal static void MapDocuments(this RouteGroupBuilder api)
    {
        api.MapGet("/general", (ClaimsPrincipal user, ErpDb db, AccountingProfile config) =>
            Get(db, user.CompanyId(), config));
        api.MapPut("/general", (GeneralSettings input, ClaimsPrincipal user, ErpDb db) =>
            TallyPilotRoutes.Atomic(db, async () =>
            {
                var company = user.CompanyId();
                var row = await db.TallyEntries.SingleOrDefaultAsync(x => x.CompanyId == company &&
                    x.Kind == "General" && x.SourceKey == "documents");
                if (row == null) db.Add(row = new TallyEntry { CompanyId = company, Kind = "General",
                    SourceKey = "documents", Payload = "" });
                row.Payload = JsonSerializer.Serialize(input);
                row.Stamp = DateTime.UtcNow;
                return Results.NoContent();
            })).RequireAuthorization(p => p.RequireRole(Roles.Admin));
    }

    internal static async Task<Dictionary<int,string?>> Addresses(ErpDb db, Guid company, int[] ids)
    {
        if (ids.Length == 0) return new();
        var rows = await db.TallyEntries.AsNoTracking().Where(x => x.CompanyId == company &&
            x.TargetId != null && ids.Contains(x.TargetId.Value) &&
            ((x.Kind == "Customer" && x.Accepted != null) || x.Kind == "BillingAddress"))
            .Select(x => new { x.TargetId, x.Kind, x.Payload, x.Accepted }).ToListAsync();
        var result = new Dictionary<int,string?>();
        foreach (var row in rows.OrderBy(x => x.Kind == "BillingAddress"))
            result[row.TargetId!.Value] = row.Kind == "BillingAddress" ? row.Payload :
                JsonSerializer.Deserialize<TallyRow>(row.Accepted!)?.Address;
        return result;
    }

    internal static async Task SetAddress(ErpDb db, Customer c, string? address)
    {
        if (address == null) return;
        var value = address.Trim();
        if ((await Addresses(db, c.CompanyId, [c.Id])).GetValueOrDefault(c.Id) == value) return;
        var row = await db.TallyEntries.SingleOrDefaultAsync(x => x.CompanyId == c.CompanyId &&
            x.Kind == "BillingAddress" && x.TargetId == c.Id);
        if (value.Length == 0) { if (row != null) db.Remove(row); return; }
        if (row == null) db.Add(row = new TallyEntry { CompanyId = c.CompanyId, Kind = "BillingAddress",
            TargetId = c.Id, SourceKey = c.Id.ToString(), Payload = "" });
        row.Payload = value;
        row.Stamp = DateTime.UtcNow;
    }

    internal static PartyDetails Buyer(Customer c, Dictionary<int,string?> addresses) =>
        new(c.Name, c.Email, c.Phone, c.Gstin, addresses.GetValueOrDefault(c.Id));

    internal static async Task<QuoteSheet> Snapshot(ErpDb db, AccountingProfile config, Enquiry e, QuoteSheet sheet, string? extra)
    {
        var settings = await Get(db, e.CompanyId, config);
        var buyer = Buyer(e.Customer!, await Addresses(db, e.CompanyId, [e.CustomerId]));
        return sheet with { Details = new(settings.Seller, buyer, settings.For("Quote"), extra?.Trim() ?? "") };
    }
}
