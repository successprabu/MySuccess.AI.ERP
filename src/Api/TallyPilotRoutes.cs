using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MySuccess.Domain;

namespace MySuccess.Api;

public record AcceptMaster(DateTime Stamp, int? TargetId, string? Sku, decimal? Price, int? PreviousProductId = null, bool Unlink = false);
public static partial class TallyPilotRoutes
{
    internal static async Task<IResult> Atomic(ErpDb db, Func<Task<IResult>> action)
    {
        try
        {
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                var result = await action();
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                return result;
            });
        }
        catch (DbUpdateException e) when (e.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        {
            return Results.Conflict(new { error = "Duplicate SKU or mapping. Refresh and check the existing master." });
        }
    }

    internal static bool IsCurrentMaster(TallyRow row, string? accepted) => Master(row)==accepted;
    static string Master(TallyRow row) => JsonSerializer.Serialize(row with { Quantity = null, Locations = null });
    static TallyRow Read(TallyEntry e) => JsonSerializer.Deserialize<TallyRow>(e.Payload)!;
    static int Age(AccountingProfile config) => Math.Clamp(config.GetValue("Tally:FreshMinutes", 30), 1, 1440);
    static bool IsMaster(TallyEntry e) => e.Kind is "Product" or "Customer";

    internal static string Availability(bool enabled, DateTime? stamp, string? result, DateTime cutoff) =>
        !enabled ? "Disconnected" : stamp == null ? "Waiting" : stamp < cutoff ? "No recent report" :
        result == "Tally unavailable" ? "Offline" : result?.StartsWith("OK ") == true ? "Online" : "Sync error";

    internal static async Task<string> StockStatus(ErpDb db, Guid company, AccountingProfile config)
    {
        var latest = await db.TallyEntries.AsNoTracking().Where(x => x.CompanyId == company && x.Kind == "Run")
            .OrderByDescending(x => x.Id).Select(x => new { x.Stamp,x.Payload }).FirstOrDefaultAsync();
        return Availability(await Paired(db,company,config),latest?.Stamp,latest?.Payload,DateTime.UtcNow.AddMinutes(-Delay(config)));
    }

    public static void MapTallyPilot(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/tally/pilot").RequireAuthorization(p => p.RequireRole(Roles.Admin));
        MapKeys(app, admin);
        MapFinance(app, admin);
        admin.MapGet("/status", async (ClaimsPrincipal user, ErpDb db, AccountingProfile config) =>
        {
            var company = user.CompanyId();
            var entries = db.TallyEntries.AsNoTracking().Where(x => x.CompanyId == company);
            var history = await entries.Where(x => x.Kind == "Run").OrderByDescending(x => x.Id).Take(20)
                .Select(x => new { x.Id, x.Stamp, result = x.Payload }).ToListAsync();
            var last = await entries.Where(x => x.Kind == "MasterCursor").Select(x => (DateTime?)x.Stamp).SingleOrDefaultAsync()
                ?? await entries.Where(x => x.Kind == "Product").MaxAsync(x => (DateTime?)x.Stamp);
            var state = await entries.SingleOrDefaultAsync(x => x.Kind == "State");
            var enabled = await Paired(db,company,config);
            var cloud = Cloud(config) && company == config.GetValue<Guid>("CompanyId");
            var period = config["Tally:From"] + "_" + config["Tally:To"];
            var finance = enabled && config.GetValue<bool>("Tally:Finance");
            var financeLast = await entries.Where(x => x.Kind == "FinanceCursor" && x.SourceKey == period && x.Accepted == config.Provider)
                .Select(x => (DateTime?)x.Stamp).SingleOrDefaultAsync();
            var latest = history.FirstOrDefault();
            var cutoff = DateTime.UtcNow.AddMinutes(-Delay(config));
            var availability = Availability(enabled,latest?.Stamp,latest?.result,cutoff);
            var delayed = enabled && (last == null || last < cutoff);
            var financeDelayed = finance && (financeLast == null || financeLast < cutoff);
            return new { availability, delayed, finance, financeLast, financeDelayed, delayMinutes = Delay(config),
                enabled, cloud, company = enabled || cloud ? config["Tally:Company"] : null, history, last,
                pending = state?.Payload == "Requested", freshMinutes = Age(config),
                stale = availability != "Online" || delayed || last == null || last < DateTime.UtcNow.AddMinutes(-Age(config)) || state?.Payload == "Failed" };
        });
        admin.MapGet("/product-links/{id:int}/history", async (int id, ClaimsPrincipal user, ErpDb db) =>
        {
            var company = user.CompanyId();
            if (!await db.TallyEntries.AnyAsync(x => x.CompanyId == company && x.Kind == "Product" && x.Id == id))
                return Results.NotFound();
            var changes = new List<object>();
            var approvals = db.TallyEntries.AsNoTracking().Where(x => x.CompanyId == company && x.Kind == "Approval")
                .OrderByDescending(x => x.Id).Select(x => new { x.Stamp, x.Payload });
            await foreach (var record in approvals.AsAsyncEnumerable())
            {
                using var doc = JsonDocument.Parse(record.Payload);
                var entry = doc.RootElement;
                if (!entry.TryGetProperty("Id", out var key) || key.GetInt32() != id) continue;
                changes.Add(new { record.Stamp, change = entry.Clone() });
                if (changes.Count == 20) break;
            }
            return Results.Ok(changes);
        });
        admin.MapGet("/product-links", async (ClaimsPrincipal user, ErpDb db) =>
        {
            var company = user.CompanyId();
            var products = await db.Products.AsNoTracking().Where(p => p.CompanyId == company)
                .OrderBy(p => p.Sku).Select(p => new { p.Id,p.Sku,p.Name,p.Unit,p.Price,p.IsActive }).ToListAsync();
            var entries = await db.TallyEntries.AsNoTracking().Where(x => x.CompanyId == company && x.Kind == "Product")
                .OrderBy(x => x.Id).ToListAsync();
            var stock = entries.Select(e =>
            {
                var row = Read(e);
                return new { e.Id, e.Stamp, productId = e.TargetId, row.Name, row.Unit, row.Quantity,
                    row.Rate, current = !row.BalanceMissing && e.Accepted == Master(row) };
            });
            return Results.Ok(new { products, stock });
        });
        admin.MapGet("/masters", async (ClaimsPrincipal user, ErpDb db, string kind, int page, string? q) =>
        {
            if (kind is not ("Product" or "Customer") || page is < 0 or > 1000) return Results.BadRequest();
            var company = user.CompanyId();
            var entries = await db.TallyEntries.AsNoTracking().Where(x => x.CompanyId == company && x.Kind == kind)
                .OrderBy(x => x.Id).ToListAsync();
            var matching = entries.Select(e => new { e.Id, e.TargetId, e.Stamp, row = Read(e), e.Accepted })
                .Where(x => string.IsNullOrWhiteSpace(q) || x.row.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
                .Select(x => new { x.Id, x.TargetId, x.Stamp, x.row, review = Master(x.row) != x.Accepted }).ToList();
            return Results.Ok(new { total = matching.Count, rows = matching.OrderByDescending(x => x.row.BalanceMissing).ThenByDescending(x => x.review).Skip(page * 25).Take(25) });
        });
        admin.MapPost("/request", (ClaimsPrincipal user, ErpDb db, AccountingProfile config) => Atomic(db, async () =>
        {
            var company = user.CompanyId();
            if (!await Paired(db,company,config)) return Results.Conflict(new { error = "Connector disabled." });
            var state = await db.TallyEntries.SingleOrDefaultAsync(x => x.CompanyId == company && x.Kind == "State");
            if (state == null) db.Add(new TallyEntry { CompanyId = company, Kind = "State", SourceKey = "sync",
                Payload = "Requested", Stamp = DateTime.UtcNow });
            else { state.Payload = "Requested"; state.Stamp = DateTime.UtcNow; }
            return Results.NoContent();
        }));
        app.MapGet("/api/tally/poll", async Task<IResult> (HttpRequest req, ErpDb db, AccountingProfile config) =>
        {
            if (!await Authorized(req, config,db)) return Results.Unauthorized();
            var company = config.GetValue<Guid>("CompanyId");
            return Results.Ok(new { requested = await db.TallyEntries.AnyAsync(x => x.CompanyId == company &&
                x.Kind == "State" && x.Payload == "Requested") });
        });
        app.MapPost("/api/tally/sync", async Task<IResult> (TallyAttempt input, HttpRequest req, ErpDb db, AccountingProfile config) =>
        {
            if (!await Authorized(req, config,db)) return Results.Unauthorized();
            if (input.Company != config["Tally:Company"] || input.Run == Guid.Empty) return Results.BadRequest();
            return await Atomic(db, () => Apply(db, config.GetValue<Guid>("CompanyId"), input, config.Provider));
        });
        admin.MapPost("/{id:int}/accept", (int id, AcceptMaster input, ClaimsPrincipal user, ErpDb db, AccountingProfile config) =>
            Atomic(db, async () =>
            {
                var company = user.CompanyId();
                var e = await db.TallyEntries.SingleOrDefaultAsync(x => x.CompanyId == company && x.Id == id);
                if (e == null || !IsMaster(e)) return Results.NotFound();
                var cutoff = DateTime.UtcNow.AddMinutes(-Delay(config));
                if (!await Paired(db,company,config) || e.Stamp != input.Stamp ||
                    !await db.TallyEntries.AnyAsync(x => x.CompanyId == company && x.Kind == "MasterCursor" &&
                        x.Stamp >= cutoff && x.Accepted == config.Provider) ||
                    !await db.TallyEntries.AnyAsync(x => x.CompanyId == company && x.Kind == "State" &&
                        x.Payload == "OK" && x.Accepted == config["Tally:Company"]))
                    return Results.Conflict(new { error = "Sync and refresh before applying this revision." });
                var previous = e.TargetId;
                if (input.PreviousProductId != null && (e.Kind != "Product" || previous != input.PreviousProductId))
                    return Results.Conflict(new { error = "The link changed. Refresh before continuing." });
                if (input.Unlink)
                {
                    if (input.PreviousProductId == null || input.TargetId != null)
                        return Results.BadRequest();
                    var check = await db.TallyEntries.SingleOrDefaultAsync(x => x.CompanyId == company &&
                        x.Kind == "PriceCheck" && x.SourceKey == e.SourceKey);
                    if (check != null) db.Remove(check);
                    e.TargetId = null;
                    e.Accepted = null;
                    RecordLink(db, user, e, previous, null);
                    return Results.NoContent();
                }
                if (previous != null && input.TargetId != previous && input.PreviousProductId == null)
                    return Results.Conflict(new { error = "This source already has a mapping." });
                var r = Read(e);
                if (r.BalanceMissing) return Results.Conflict(new { error = "Verify the closing quantity in Tally and sync again." });
                if (e.Kind == "Customer" && e.Accepted == Master(r)) return Results.NoContent();
                CompanyRecord target;
                if (e.Kind == "Customer")
                {
                    if (!string.IsNullOrEmpty(r.Email) && !new EmailAddressAttribute().IsValid(r.Email))
                        return Results.BadRequest(new { error = "Correct the email in Tally first." });
                    var customer = await db.Customers.SingleOrDefaultAsync(x => x.CompanyId == company && x.Id == input.TargetId);
                    if (customer == null && input.TargetId != null) return Results.NotFound();
                    if (await db.Customers.AnyAsync(x => x.CompanyId == company && x.Id != input.TargetId &&
                        (x.Name == r.Name || (r.Gstin != null && r.Gstin != "" && x.Gstin == r.Gstin))))
                        return Results.Conflict(new { error = "Map the existing customer by ERP ID." });
                    if (customer == null) db.Add(customer = new Customer { CompanyId = company, Name = r.Name });
                    customer.Name = r.Name;
                    if (!string.IsNullOrWhiteSpace(r.Email)) customer.Email = r.Email;
                    if (!string.IsNullOrWhiteSpace(r.Phone)) customer.Phone = r.Phone;
                    if (!string.IsNullOrWhiteSpace(r.Gstin)) customer.Gstin = r.Gstin;
                    target = customer;
                }
                else
                {
                    if (input.Price is not decimal price || price <= 0 || price > 1000000000 || decimal.Round(price,2) != price)
                        return Results.BadRequest(new { error = "Enter an approved positive INR price with up to two decimals." });
                    var product = await db.Products.SingleOrDefaultAsync(x => x.CompanyId == company && x.Id == input.TargetId);
                    if (product == null && input.TargetId != null) return Results.NotFound();
                    if (product != null && !product.IsActive) return Results.Conflict(new { error = "Choose an active product." });
                    if (product != null && product.Unit != r.Unit) return Results.Conflict(new { error = "Unit mismatch." });
                    if (product == null)
                    {
                        if (string.IsNullOrWhiteSpace(input.Sku) || input.Sku.Length > 64)
                            return Results.BadRequest(new { error = "Enter a unique SKU." });
                        db.Add(product = new Product { CompanyId = company, Name = r.Name, Unit = r.Unit!, Sku = input.Sku.Trim() });
                    }
                    if (product.Id != 0 && await db.TallyEntries.AnyAsync(x => x.CompanyId == company &&
                        x.Kind == "Product" && x.Id != e.Id && x.TargetId == product.Id))
                        return Results.Conflict(new { error = "Another stock item already maps to this product." });
                    product.Name = r.Name;
                    product.Price = price;
                    target = product;
                }
                await db.SaveChangesAsync();
                e.TargetId = target.Id;
                e.Accepted = Master(r);
                if (e.Kind == "Product")
                {
                    var priceCheck = await db.TallyEntries.SingleOrDefaultAsync(x => x.CompanyId == company &&
                        x.Kind == "PriceCheck" && x.SourceKey == e.SourceKey);
                    if (priceCheck == null) db.Add(priceCheck = new TallyEntry { CompanyId = company,
                        Kind = "PriceCheck", SourceKey = e.SourceKey, Payload = "" });
                    priceCheck.Stamp = DateTime.UtcNow;
                    priceCheck.Payload = JsonSerializer.Serialize(input.Price!.Value);
                    priceCheck.Accepted = config.Provider;
                }
                RecordLink(db, user, e, previous, input.Price);
                return Results.NoContent();
            }));
    }

    static void RecordLink(ErpDb db, ClaimsPrincipal user, TallyEntry e, int? previous, decimal? price)
    {
        db.Add(new TallyEntry { CompanyId = e.CompanyId, Kind = "Approval", SourceKey = Guid.NewGuid().ToString("N"),
            Stamp = DateTime.UtcNow, Payload = JsonSerializer.Serialize(new { e.Id, e.TargetId, previous,
                action = e.TargetId == null ? "Unlink" : previous == null ? "Link" : previous == e.TargetId ? "Review" : "Remap",
                actor = user.FindFirstValue(ClaimTypes.NameIdentifier), Price = price, e.Stamp }) });
    }

    static async Task<IResult> Apply(ErpDb db, Guid company, TallyAttempt input, string provider)
    {
        var key = input.Run.ToString("N");
        var entries = db.TallyEntries.Where(x => x.CompanyId == company);
        var previous = await entries.SingleOrDefaultAsync(x => x.Kind == "Run" && x.SourceKey == key);
        if (previous != null) return previous.Payload.StartsWith("OK ") ? Results.NoContent() : Results.Conflict();
        var state = await entries.SingleOrDefaultAsync(x => x.Kind == "State");
        if (state?.Accepted != null && state.Accepted != input.Company) return Results.Conflict();
        if (state == null) db.Add(state = new TallyEntry { CompanyId = company, Kind = "State", SourceKey = "sync", Payload = "" });
        var now = DateTime.UtcNow;
        IResult Finish(string message, bool ok = false)
        {
            db.Add(new TallyEntry { CompanyId = company, Kind = "Run", SourceKey = key, Stamp = now, Payload = message });
            state.Stamp = now;
            state.Payload = ok ? "OK" : "Failed";
            return ok || input.Batch == null ? Results.NoContent() : Results.Conflict(new { error = message });
        }
        if (input.Batch is not { } batch) return Finish(input.Failure == "Invalid" ? "Invalid Tally export" : "Tally unavailable");
        var captured = batch.Captured.UtcDateTime;
        var today = DateOnly.FromDateTime(now.AddMinutes(330));
        var mark = await entries.SingleOrDefaultAsync(x => x.Kind == "MasterCursor");
        var existing = await entries.Where(x => x.Kind == "Customer" || x.Kind == "Product").ToListAsync();
        if (mark != null && (captured <= mark.Stamp || mark.Accepted != provider)) return Finish("Older snapshot or source change blocked");
        if (batch.Products == null || batch.Customers == null || input.Proof?.KeepBills == true) return Finish("Invalid collections");
        var sentProducts = batch.Products.Length;
        var sentCustomers = batch.Customers.Length;
        var mode = input.Proof?.Basis == null ? "Full" : "Delta";
        if (input.Proof?.Basis is {} basis)
        {
            if (mark == null || mark.Payload != basis) return Finish("Checkpoint mismatch. Full reconciliation required.");
            try
            {
                batch = batch with {
                    Products = SyncIndex.Merge(existing.Where(x => x.Kind == "Product").Select(Read),batch.Products,x => x.Key),
                    Customers = SyncIndex.Merge(existing.Where(x => x.Kind == "Customer").Select(Read),batch.Customers,x => x.Key)
                };
            }
            catch (InvalidDataException) { return Finish("Invalid change IDs"); }
        }
        if (batch.Company != input.Company || captured < now.AddMinutes(-5) || captured > now.AddMinutes(1) ||
            !TallyXml.ValidRows(batch.Products, false, today) || !TallyXml.ValidRows(batch.Customers, true, today))
            return Finish("Invalid company, timestamp, duplicate or incomplete records");
        var unknown = batch.Products.Count(r => r.BalanceMissing);
        if (unknown == batch.Products.Length) return Finish("All stock quantities unknown");
        var result = SyncIndex.Masters(batch).Root();
        if (input.Proof != null && input.Proof.Result != result) return Finish("Incomplete changes. Full reconciliation required.");
        if (existing.Any(x => x.Stamp >= captured)) return Finish("Older snapshot blocked");
        var incoming = batch.Products.Select(r => (Kind: "Product", Row: r))
            .Concat(batch.Customers.Select(r => (Kind: "Customer", Row: r))).ToDictionary(x => (x.Kind, x.Row.Key));
        if (existing.Any(x => !incoming.ContainsKey((x.Kind, x.SourceKey))))
            return Finish("Missing source IDs. Reconcile deletions or partial reports.");
        var stock = await db.TallyStock.Where(x => x.CompanyId == company).ToListAsync();
        if (existing.Count == 0 && stock.Any(x => !batch.Products.Any(r => r.Name == x.Name && r.Unit == x.Unit)))
            return Finish("Reconcile legacy stock before switching connectors");
        foreach (var e in existing)
        {
            var item = incoming[(e.Kind, e.SourceKey)];
            if (item.Row.BalanceMissing && !Read(e).BalanceMissing)
                db.Add(new TallyEntry { CompanyId = company, Kind = "PriorStock", SourceKey = Guid.NewGuid().ToString("N"),
                    Stamp = e.Stamp, Payload = e.Payload });
            var json = JsonSerializer.Serialize(item.Row);
            if (e.Payload != json)
            {
                e.Payload = json;
                e.Stamp = captured;
            }
            incoming.Remove((e.Kind, e.SourceKey));
        }
        foreach (var item in incoming.Values) db.Add(new TallyEntry { CompanyId = company, Kind = item.Kind,
            SourceKey = item.Row.Key, Payload = JsonSerializer.Serialize(item.Row), Stamp = captured });
        // Keep stable IDs for unchanged stock. Missing master IDs have already been rejected.
        var live = batch.Products.Where(r => !r.BalanceMissing).ToDictionary(r => r.Name,StringComparer.OrdinalIgnoreCase);
        foreach (var old in stock)
        {
            if (!live.Remove(old.Name,out var item)) { db.Remove(old); continue; }
            if (old.Name == item.Name && old.Unit == item.Unit && old.Quantity == item.Quantity) continue;
            old.Name = item.Name;
            old.Unit = item.Unit!;
            old.Quantity = item.Quantity!.Value;
            old.SyncedAtUtc = captured;
        }
        db.AddRange(live.Values.Select(r => new TallyStock { CompanyId = company, Name = r.Name,
            Unit = r.Unit!, Quantity = r.Quantity!.Value, SyncedAtUtc = captured }));
        if (mark == null) db.Add(mark = new TallyEntry { CompanyId = company, Kind = "MasterCursor", SourceKey = "sync", Payload = "" });
        mark.Stamp = captured;
        mark.Accepted = provider;
        mark.Payload = result;
        state.Accepted = input.Company;
        return Finish($"OK · {mode} received {sentProducts} products, {sentCustomers} customers · {batch.Products.Length} products · {unknown} unknown quantities · {batch.Customers.Length} customers", true);
    }
}
