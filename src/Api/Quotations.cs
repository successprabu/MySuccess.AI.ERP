using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MySuccess.Domain;

namespace MySuccess.Api;

public record DraftQuote(int EnquiryId, int PreviousRevision, DateOnly ValidUntil, [Required] decimal? TaxPercent, [StringLength(2000)] string? AdditionalTerms = null);
internal record ReviewQuote([Required] bool? Approve, string? ConfirmRecipient, StockShortage[]? AcknowledgeStockShortages = null);

public static class Quotations
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddMinutes(330));
    private static QuoteSheet Read(QuoteRevision q) => JsonSerializer.Deserialize<QuoteSheet>(q.Snapshot)!;
    private static object View(QuoteRevision q) => new
    {
        q.Id, q.EnquiryId, q.Revision, q.CreatedUtc, q.ReviewedUtc, q.Approved, sheet = Read(q)
    };
    private static IResult Conflict(string error) => Results.Conflict(new { error });

    // Serialize decisions on the latest revision and the customer/product records it relies on.
    private static Task<IResult> Write(ErpDb db, Func<Task<IResult>> change) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var result = await change();
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return result;
        });

    private static Task<Enquiry?> Find(ErpDb db, Guid company, int id) =>
        db.Enquiries.Include(e => e.Customer).Include(e => e.Lines).ThenInclude(l => l.Product)
            .SingleOrDefaultAsync(e => e.CompanyId == company && e.Id == id);

    internal static QuoteSheet? Price(Enquiry e, DateOnly until, decimal tax)
    {
        if (e.Customer is not { IsActive: true } c || c.CompanyId != e.CompanyId || e.Lines.Count == 0 ||
            e.Lines.Any(l => l.Product is not { IsActive: true, Price: > 0 } p ||
                p.CompanyId != e.CompanyId || l.Quantity <= 0 || string.IsNullOrWhiteSpace(p.Unit))) return null;
        return new(c.Name, c.Email?.Trim(), until, tax, e.Lines.OrderBy(l => l.Id).Select(l =>
            new PricedItem(l.Product!.Sku, l.Product.Name, l.Product.Unit, l.Quantity, l.Product.Price)).ToArray());
    }

    // Mail quantities can be 50 in the snapshot and 50.000 after SQL reload.
    // Compare exact JSON values, including totals and line order, without rounding.
    private static bool SameSnapshot(QuoteRevision saved, QuoteSheet fresh) =>
        JsonElement.DeepEquals(JsonSerializer.Deserialize<JsonElement>(saved.Snapshot),
            JsonSerializer.SerializeToElement(fresh));

    private static string? RevisionIssue(QuoteRevision q, Enquiry e)
    {
        var sheet = Read(q);
        if (sheet.ValidUntil < Today)
            return "This quotation expired. Choose a new validity date and create a new revision.";
        var fresh = Price(e, sheet.ValidUntil, sheet.TaxPercent);
        if (fresh == null)
            return "Check that the customer and products are active and have valid quantities, units and prices.";
        if (string.IsNullOrWhiteSpace(fresh.Recipient) || sheet.Recipient != fresh.Recipient)
            return "The customer email is missing or has changed. Verify it in Customers and create a new revision.";
        if (sheet.Customer != fresh.Customer)
            return "The customer name changed. Verify the customer and create a new revision.";
        if (SameSnapshot(q, fresh with { Details = sheet.Details })) return null;
        if (sheet.Items.Length != fresh.Items.Length)
            return "The list of products changed. Review the enquiry and create a new revision.";
        for (var i = 0; i < sheet.Items.Length; i++)
        {
            var before = sheet.Items[i];
            var after = fresh.Items[i];
            if (before == after) continue;
            var field = before.Sku != after.Sku || before.Name != after.Name ? "product" :
                before.Unit != after.Unit ? "unit" : before.Quantity != after.Quantity ? "quantity" : "rate";
            return $"{before.Sku}: the {field} changed. Check the enquiry and create a new revision.";
        }
        return "The quotation totals or stored details changed. Review the figures and create a new revision.";
    }

    public static void MapQuotations(this RouteGroupBuilder api)
    {
        var routes = api.MapGroup("/quotations");
        routes.MapGet("/", async (ClaimsPrincipal user, ErpDb db, int? enquiryId) =>
        {
            var company = user.CompanyId();
            var rows = await db.QuoteRevisions.AsNoTracking()
                .Where(q => q.CompanyId == company && (enquiryId == null || q.EnquiryId == enquiryId))
                .OrderByDescending(q => q.Id).Take(100).ToListAsync();
            return rows.Select(View);
        });

        routes.MapGet("/readiness/{id:int}", async Task<IResult> (int id, ClaimsPrincipal user, ErpDb db, AccountingProfile config) =>
        {
            var enquiry = await Find(db,user.CompanyId(),id);
            if (enquiry == null) return Results.NotFound();
            var check = new QuoteCheck();
            var reason = await TallyPilotRoutes.BlockReason(db,config,enquiry,check);
            return Results.Ok(new { ready = reason == null, reason, check.Warnings, check.Notices, check.LastSyncUtc });
        }).RequireAuthorization(p => p.RequireRole(Roles.Admin, Roles.Sales));

        routes.MapPost("/draft", (DraftQuote input, ClaimsPrincipal user, ErpDb db, AccountingProfile config) => Write(db, async () =>
        {
            if (input.TaxPercent is not decimal tax || tax is < 0 or > 100 || decimal.Round(tax, 2) != tax ||
                input.ValidUntil < Today || input.PreviousRevision < 0)
                return Results.BadRequest(new { error = "Check validity and enter a tax percentage from 0 to 100 with up to two decimals." });
            var company = user.CompanyId();
            var e = await Find(db, company, input.EnquiryId);
            if (e == null) return Results.NotFound();
            if (e.Status is not (EnquiryStatus.Open or EnquiryStatus.Quoted))
                return Conflict("Review and open this enquiry before drafting.");
            if (await TallyPilotRoutes.BlockReason(db,config,e,new QuoteCheck()) is {} reason) return Conflict(reason);
            var sheet = Price(e, input.ValidUntil, tax);
            if (sheet == null || sheet.Items.Any(i => i.Amount <= 0))
                return Conflict("Check the active customer, product units and positive prices.");
            sheet = await DocumentSettings.Snapshot(db, config, e, sheet, input.AdditionalTerms);
            var snapshot = JsonSerializer.Serialize(sheet);
            var last = await db.QuoteRevisions.Where(q => q.CompanyId == company && q.EnquiryId == e.Id)
                .OrderByDescending(q => q.Revision).FirstOrDefaultAsync();
            if (last != null && last.Revision == input.PreviousRevision + 1 && SameSnapshot(last, sheet))
                return Results.Ok(View(last));
            if ((last?.Revision ?? 0) != input.PreviousRevision)
                return Conflict("Another revision exists. Refresh the quotation.");
            var draft = new QuoteRevision
            {
                CompanyId = company, EnquiryId = e.Id, Revision = input.PreviousRevision + 1,
                Snapshot = snapshot, CreatedUtc = DateTime.UtcNow,
                CreatedBy = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!)
            };
            e.Status = EnquiryStatus.Open;
            db.Add(draft);
            await db.SaveChangesAsync();
            return Results.Ok(View(draft));
        })).RequireAuthorization(p => p.RequireRole(Roles.Admin, Roles.Sales));

        routes.MapPost("/{id:int}/review", (int id, ReviewQuote input, ClaimsPrincipal user, ErpDb db, AccountingProfile config) => Write(db, async () =>
        {
            var company = user.CompanyId();
            var q = await db.QuoteRevisions.SingleOrDefaultAsync(x => x.CompanyId == company && x.Id == id);
            if (q == null) return Results.NotFound();
            var e = await Find(db, company, q.EnquiryId);
            if (e?.Status != EnquiryStatus.Open || q.Approved != null || input.Approve == null ||
                await db.QuoteRevisions.AnyAsync(x => x.CompanyId == company && x.EnquiryId == q.EnquiryId && x.Revision > q.Revision))
                return Conflict("Only the latest pending revision on an open enquiry can be reviewed.");
            if (input.Approve == true)
            {
                var check = new QuoteCheck();
                if (await TallyPilotRoutes.BlockReason(db,config,e,check) is {} reason) return Conflict(reason);
                var warnings = check.Warnings;
                if (!warnings.SequenceEqual(input.AcknowledgeStockShortages ?? []))
                    return Conflict("Stock warning changed or unconfirmed. Refresh and verify the current balance before approval.");
                var reviewed = Read(q);
                if (reviewed.Details is {} details && details.Buyer != DocumentSettings.Buyer(e.Customer!,
                    await DocumentSettings.Addresses(db, e.CompanyId, [e.CustomerId])))
                    return Conflict("Customer details changed. Create a new revision to include the updates.");
                var email = reviewed.Recipient;
                if (RevisionIssue(q, e) is {} issue) return Conflict(issue);
                if (string.IsNullOrWhiteSpace(email) || input.ConfirmRecipient != email)
                    return Conflict("The confirmed email does not match this draft. Refresh and verify the recipient.");
                if (!QuotePdf.Supported(Read(q)))
                    return Conflict("PDF export currently requires printable English characters in company, customer, terms and item fields.");
                if (warnings.Count > 0 || check.Notices.Count > 0)
                    db.Add(new TallyEntry {
                        CompanyId=company, Kind="QuoteWarning", SourceKey=q.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        Stamp=DateTime.UtcNow, Payload=JsonSerializer.Serialize(new { q.Id, q.Revision, warnings, check.Notices, check.LastSyncUtc, check.UncertainStock,
                            actor=user.FindFirstValue(ClaimTypes.NameIdentifier) })
                    });
                e.Status = EnquiryStatus.Quoted;
            }
            q.Approved = input.Approve;
            q.ReviewedBy = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
            q.ReviewedUtc = DateTime.UtcNow;
            return Results.Ok(View(q));
        })).RequireAuthorization(p => p.RequireRole(Roles.Admin, Roles.Sales));

        routes.MapGet("/{id:int}/pdf", async Task<IResult> (int id, ClaimsPrincipal user, ErpDb db, HttpResponse response) =>
        {
            response.Headers.CacheControl = "private, no-store";
            var company = user.CompanyId();
            var q = await db.QuoteRevisions.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == company && x.Id == id);
            if (q == null) return Results.NotFound();
            var e = await Find(db, company, q.EnquiryId);
            if (q.Approved != true || e?.Status != EnquiryStatus.Quoted || RevisionIssue(q, e) != null ||
                await db.QuoteRevisions.AnyAsync(x => x.CompanyId == company && x.EnquiryId == q.EnquiryId && x.Revision > q.Revision))
                return Conflict("Download requires the current, unexpired approved revision and unchanged customer and prices.");
            var key=q.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var audit = await db.TallyEntries.Where(x=>x.CompanyId==company && x.Kind=="QuoteWarning" && x.SourceKey==key)
                .Select(x=>x.Payload).SingleOrDefaultAsync();
            var pendingStock = false;
            var uncertain = false;
            if (audit != null)
            {
                using var doc = JsonDocument.Parse(audit);
                pendingStock = doc.RootElement.GetProperty("warnings").GetArrayLength() > 0;
                uncertain = doc.RootElement.TryGetProperty("UncertainStock", out var flag) && flag.GetBoolean();
            }
            return Results.File(QuotePdf.Render(q, Read(q), pendingStock, uncertain), "application/pdf", $"Q-{q.EnquiryId}-R{q.Revision}.pdf");
        });
    }
}
