using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MySuccess.Domain;

namespace MySuccess.Api;

public record CustomerRequest([Required, StringLength(200)] string Name, [EmailAddress, StringLength(200)] string? Email,
    [StringLength(30)] string? Phone, [StringLength(15)] string? Gstin, bool IsActive = true, [StringLength(1500)] string? Address = null);
public record ProductRequest([Required, StringLength(64)] string Sku, [Required, StringLength(200)] string Name,
    [Required, StringLength(20)] string Unit, [Range(0, 1_000_000_000)] decimal Price, bool IsActive = true);
public record EnquiryLineRequest(int ProductId, [Range(0.001, 1_000_000_000)] decimal Quantity);
public record EnquiryRequest(int CustomerId, [Required, StringLength(64)] string Source, [StringLength(200)] string? EventId,
    DateOnly? RequiredBy, [StringLength(2000)] string? Notes, [Required, MinLength(1), MaxLength(100)] EnquiryLineRequest[] Lines);
public record StatusRequest(EnquiryStatus Status);
public record PreviewLines([Required, StringLength(12000)] string Text);
public record StockRequest([Required, MinLength(1), MaxLength(20000)] StockItem[] Items);

public static class Endpoints
{
    public static void MapErp(this IEndpointRouteBuilder app)
    {
        app.MapTallyPilot();
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapQuotations();
        api.MapDocuments();
        api.MapGet("/customers", async (string? q, ClaimsPrincipal user, ErpDb db) =>
        {
            var company = user.CompanyId();
            var rows = await db.Customers.Where(x => x.CompanyId == company && (q == null || x.Name.Contains(q)))
                .OrderBy(x => x.Name).Take(500).ToListAsync();
            var addresses = await DocumentSettings.Addresses(db, company, rows.Select(x => x.Id).ToArray());
            return rows.Select(x => new { x.Id, x.Name, x.Email, x.Phone, x.Gstin, x.IsActive, x.CompanyId,
                address = addresses.GetValueOrDefault(x.Id) });
        });
        api.MapPost("/customers", (CustomerRequest input, ClaimsPrincipal user, ErpDb db) => TallyPilotRoutes.Atomic(db, async () =>
        {
            var customer = new Customer { CompanyId = user.CompanyId(), Name = input.Name };
            Apply(customer, input);
            db.Add(customer);
            await db.SaveChangesAsync();
            await DocumentSettings.SetAddress(db, customer, input.Address);
            return Results.Created($"/api/customers/{customer.Id}", customer);
        })).RequireAuthorization(p => p.RequireRole(Roles.Admin, Roles.Sales));
        api.MapPut("/customers/{id:int}", (int id, CustomerRequest input, ClaimsPrincipal user, ErpDb db) => TallyPilotRoutes.Atomic(db, async () =>
        {
            var company = user.CompanyId();
            var customer = await db.Customers.SingleOrDefaultAsync(x => x.Id == id && x.CompanyId == company);
            if (customer is null) return Results.NotFound();
            Apply(customer, input);
            await DocumentSettings.SetAddress(db, customer, input.Address);
            return Results.Ok(customer);
        })).RequireAuthorization(p => p.RequireRole(Roles.Admin, Roles.Sales));

        api.MapGet("/products", (string? q, ClaimsPrincipal user, ErpDb db) =>
        {
            var company = user.CompanyId();
            return db.Products.Where(x => x.CompanyId == company && (q == null || x.Name.Contains(q) || x.Sku.Contains(q)))
                .OrderBy(x => x.Sku).Take(500).ToListAsync();
        });
        // Prices are the approved price list, so only administrators may change products.
        api.MapPost("/products", (ProductRequest input, ClaimsPrincipal user, ErpDb db) =>
        {
            var product = new Product { CompanyId = user.CompanyId(), Sku = input.Sku, Name = input.Name, Unit = input.Unit };
            Apply(product, input);
            db.Add(product);
            return Save(db, () => Results.Created($"/api/products/{product.Id}", product));
        }).RequireAuthorization(p => p.RequireRole(Roles.Admin));
        api.MapPut("/products/{id:int}", async (int id, ProductRequest input, ClaimsPrincipal user, ErpDb db) =>
        {
            var company = user.CompanyId();
            var product = await db.Products.SingleOrDefaultAsync(x => x.Id == id && x.CompanyId == company);
            if (product is null) return Results.NotFound();
            Apply(product, input);
            return await Save(db, () => Results.Ok(product));
        }).RequireAuthorization(p => p.RequireRole(Roles.Admin));

        api.MapGet("/enquiries", (ClaimsPrincipal user, ErpDb db) =>
        {
            var company = user.CompanyId();
            return Summaries(db, company, 200);
        });
        // A read-only, strict import for item lists copied from email or chat.
        // Never use a sender, price, recipient or company supplied by the message.
        api.MapPost("/enquiries/preview/v1", async Task<IResult> (PreviewLines input, ClaimsPrincipal user, ErpDb db) =>
        {
            var company = user.CompanyId();
            var lines = input.Text.Split('\n',StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length is < 1 or > 100) return Results.BadRequest(new { error = "Use 1 to 100 item lines." });
            var parsed = new List<(string Sku,decimal Quantity,string Unit)>();
            foreach (var line in lines)
            {
                var cells = line.Split('|',StringSplitOptions.TrimEntries);
                if (cells.Length != 3 || cells[0].Length is < 1 or > 64 || cells[2].Length is < 1 or > 20 ||
                    !decimal.TryParse(cells[1],System.Globalization.NumberStyles.AllowDecimalPoint,
                        System.Globalization.CultureInfo.InvariantCulture,out var qty) ||
                    qty is < 0.001m or > 1000000000m || decimal.Round(qty,3) != qty ||
                    parsed.Any(x => x.Sku.Equals(cells[0],StringComparison.OrdinalIgnoreCase)))
                    return Results.BadRequest(new { error = $"Check item {parsed.Count+1}. Use one line per SKU with quantity and unit." });
                parsed.Add((cells[0],qty,cells[2]));
            }
            var skus = parsed.Select(x => x.Sku).ToArray();
            var matches = await db.Products.AsNoTracking().Where(x => x.CompanyId == company && x.IsActive && skus.Contains(x.Sku))
                .Select(x => new { x.Id,x.Sku,x.Unit }).ToListAsync();
            var suggestions = new List<EnquiryLineRequest>();
            foreach (var line in parsed)
            {
                var found = matches.Where(x => line.Sku.Equals(x.Sku,StringComparison.OrdinalIgnoreCase)
                    && line.Unit.Equals(x.Unit,StringComparison.OrdinalIgnoreCase)).ToArray();
                if (found.Length != 1) return Results.Conflict(new { error = $"Check SKU and unit on item {suggestions.Count+1}." });
                suggestions.Add(new(found[0].Id,line.Quantity));
            }
            return Results.Ok(new { needsReview = true, lines = suggestions });
        }).RequireAuthorization(p => p.RequireRole(Roles.Admin, Roles.Sales));
        api.MapPost("/enquiries", async (EnquiryRequest input, ClaimsPrincipal user, ErpDb db) =>
        {
            var company = user.CompanyId();
            var ids = input.Lines.Select(x => x.ProductId).Distinct().ToArray();
            // Customer and products must belong to the caller's company.
            if (!await db.Customers.AnyAsync(x => x.Id == input.CustomerId && x.CompanyId == company && x.IsActive) ||
                await db.Products.CountAsync(x => ids.Contains(x.Id) && x.CompanyId == company && x.IsActive) != ids.Length)
                return Results.BadRequest(new { error = "Unknown or inactive customer or product." });
            var enquiry = new Enquiry
            {
                CompanyId = company,
                CustomerId = input.CustomerId,
                Source = input.Source,
                EventId = string.IsNullOrWhiteSpace(input.EventId) ? Guid.NewGuid().ToString("N") : input.EventId,
                RequiredBy = input.RequiredBy,
                Notes = input.Notes,
                ReceivedAtUtc = DateTime.UtcNow,
                Lines = [.. input.Lines.Select(x => new EnquiryLine { ProductId = x.ProductId, Quantity = x.Quantity })]
            };
            db.Add(enquiry);
            return await Save(db, () => Results.Created($"/api/enquiries/{enquiry.Id}", new { enquiry.Id }));
        }).RequireAuthorization(p => p.RequireRole(Roles.Admin, Roles.Sales));
        api.MapPut("/enquiries/{id:int}/status", async (int id, StatusRequest input, ClaimsPrincipal user, ErpDb db) =>
        {
            if (!Enum.IsDefined(input.Status)) return Results.BadRequest(new { error = "Unknown status." });
            var company = user.CompanyId();
            var enquiry = await db.Enquiries.SingleOrDefaultAsync(x => x.Id == id && x.CompanyId == company);
            if (enquiry is null) return Results.NotFound();
            if (input.Status == EnquiryStatus.Quoted && enquiry.Status != EnquiryStatus.Quoted)
                return Results.BadRequest(new { error = "Approve a quotation to mark this enquiry quoted." });
            enquiry.Status = input.Status;
            return await Save(db, () => Results.NoContent());
        }).RequireAuthorization(p => p.RequireRole(Roles.Admin, Roles.Sales));

        api.MapGet("/dashboard", async (ClaimsPrincipal user, ErpDb db, AccountingProfile config) =>
        {
            var company = user.CompanyId();
            var enquiries = db.Enquiries.Where(x => x.CompanyId == company);
            var byStatus = await enquiries.GroupBy(x => x.Status)
                .Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync();
            var lastSync = await db.TallyEntries.Where(x => x.CompanyId == company && x.Kind == "MasterCursor")
                .Select(x => (DateTime?)x.Stamp).SingleOrDefaultAsync() ?? await db.TallyStock.Where(x => x.CompanyId == company)
                .MaxAsync(x => (DateTime?)x.SyncedAtUtc);
            return new
            {
                customers = await db.Customers.CountAsync(x => x.CompanyId == company && x.IsActive),
                products = await db.Products.CountAsync(x => x.CompanyId == company && x.IsActive),
                byStatus = byStatus.Select(x => new { status = x.Status.ToString(), x.Count }),
                seller = (await DocumentSettings.Get(db, company, config)).Seller,
                orders = await Orders.Counts(db, company),
                recent = await Summaries(db, company, 5),
                tallyStatus = await TallyPilotRoutes.StockStatus(db,company,config),
                tallyLastSyncUtc = lastSync is null ? (DateTime?)null : DateTime.SpecifyKind(lastSync.Value, DateTimeKind.Utc)
            };
        });

        api.MapGet("/tally/availability", async (ClaimsPrincipal user, ErpDb db, AccountingProfile config) =>
        {
            var company = user.CompanyId();
            var last = await db.TallyEntries.Where(x => x.CompanyId == company && x.Kind == "MasterCursor")
                .Select(x => (DateTime?)x.Stamp).SingleOrDefaultAsync();
            return new { status = await TallyPilotRoutes.StockStatus(db,company,config), last };
        });

        api.MapGet("/tally/stock", async Task<IResult> (ClaimsPrincipal user, ErpDb db) =>
        {
            var company = user.CompanyId();
            // Read one company snapshot, projecting only stock fields to non-admin users.
            var products = await db.TallyEntries.AsNoTracking().Where(x => x.CompanyId == company && x.Kind == "Product")
                .Select(x => new { x.Id, x.Stamp, x.Payload, x.TargetId, x.Accepted }).ToListAsync();
            if (products.Count == 0)
                return Results.Ok(await db.TallyStock.Where(x => x.CompanyId == company).OrderBy(x => x.Name).Take(500).ToListAsync());
            var checkedAt = await db.TallyEntries.Where(x => x.CompanyId == company && x.Kind == "MasterCursor")
                .Select(x => (DateTime?)x.Stamp).SingleOrDefaultAsync();
            var links=await db.Products.AsNoTracking().Where(x=>x.CompanyId==company)
                .Select(x=>new {x.Id,x.Sku,x.IsActive,x.Unit,x.Name}).ToDictionaryAsync(x=>x.Id);
            return Results.Ok(products.Select(x =>
            {
                var r = System.Text.Json.JsonSerializer.Deserialize<TallyRow>(x.Payload)!;
                var product=x.TargetId is int id ? links.GetValueOrDefault(id) : null;
                var mapping=product==null ? "Not linked" : !product.IsActive ? "Inactive" :
                    (product.Name!=r.Name || product.Unit!=r.Unit || !TallyPilotRoutes.IsCurrentMaster(r,x.Accepted))
                        ? "Review required" : "Linked";
                return new { x.Id, companyId = company, productId=product?.Id, sku=product?.Sku, mapping, r.Name, r.Unit, r.Quantity, r.BalanceMissing, syncedAtUtc = checkedAt ?? x.Stamp };
            }).OrderByDescending(r => r.BalanceMissing).ThenBy(r => r.Name).Take(500).ToArray());
        });

        // The local connector authenticates with its own key. The company comes from server configuration.
        app.MapPost("/api/tally/stock", async (StockRequest input, HttpRequest request, IConfiguration config, ErpDb db) =>
        {
            var key = config["Tally:ApiKey"];
            if (key is not { Length: >= 32 } || !CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(request.Headers["X-Connector-Key"].ToString()), Encoding.UTF8.GetBytes(key)))
                return Results.Unauthorized();
            if (!string.IsNullOrWhiteSpace(config["Tally:Company"]))
                return Results.Conflict(new { error = "Use the full Tally sync endpoint." });
            if (input.Items.Any(x => string.IsNullOrWhiteSpace(x.Name) || x.Name.Length > 450 ||
                                     string.IsNullOrWhiteSpace(x.Unit) || x.Unit.Length > 450))
                return Results.BadRequest(new { error = "Invalid stock item." });
            var company = config.GetValue<Guid>("CompanyId");
            var now = DateTime.UtcNow;
            db.RemoveRange(await db.TallyStock.Where(x => x.CompanyId == company).ToListAsync());
            db.AddRange(input.Items.Select(x => new TallyStock
                { CompanyId = company, Name = x.Name, Unit = x.Unit, Quantity = x.Quantity, SyncedAtUtc = now }));
            return await Save(db, () => Results.NoContent()); // one transaction: all or nothing
        });
    }

    private static async Task<object[]> Summaries(ErpDb db, Guid company, int count)
    {
        var rows = await db.Enquiries.Where(x => x.CompanyId == company && x.Customer!.CompanyId == company)
            .OrderByDescending(x => x.Id).Take(count).Select(x => new {
                x.Id, x.Customer, x.CustomerId, x.Source, x.Status, x.RequiredBy, x.Notes, x.ReceivedAtUtc,
                Lines = x.Lines.Select(l => new { l.Product!.Sku, l.Quantity, l.Product.Unit }).ToList()
            }).ToListAsync();
        var addresses = await DocumentSettings.Addresses(db, company, rows.Select(x => x.CustomerId).ToArray());
        return rows.Select(x => new { x.Id, Customer = x.Customer!.Name,
            Buyer = DocumentSettings.Buyer(x.Customer!, addresses), x.Source, Status = x.Status.ToString(),
            x.RequiredBy, x.Notes, x.ReceivedAtUtc, x.Lines }).ToArray();
    }

    private static void Apply(Customer target, CustomerRequest input)
    {
        target.Name = input.Name.Trim();
        target.Email = input.Email;
        target.Phone = input.Phone;
        target.Gstin = input.Gstin;
        target.IsActive = input.IsActive;
    }

    private static void Apply(Product target, ProductRequest input)
    {
        target.Sku = input.Sku.Trim();
        target.Name = input.Name.Trim();
        target.Unit = input.Unit.Trim();
        target.Price = input.Price;
        target.IsActive = input.IsActive;
    }

    private static async Task<IResult> Save(ErpDb db, Func<IResult> success)
    {
        try
        {
            await db.SaveChangesAsync();
            return success();
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return Results.Conflict(new { error = "That record already exists." });
        }
    }
}
