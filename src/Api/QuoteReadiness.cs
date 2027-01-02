using Microsoft.EntityFrameworkCore;
using MySuccess.Domain;
using System.Text.Json;

namespace MySuccess.Api;

internal record StockShortage(string Sku, decimal Balance, string Unit, decimal Requested);

internal sealed class QuoteCheck
{
    public List<StockShortage> Warnings { get; } = [];
    public List<string> Notices { get; } = [];
    public DateTime? LastSyncUtc { get; set; }
    public bool UncertainStock { get; set; }

    public void FlagStock(string message)
    {
        Notices.Add(message);
        UncertainStock = true;
    }
}

public static partial class TallyPilotRoutes
{
    static int Delay(AccountingProfile config) => Math.Min(Age(config), Math.Clamp(config.GetValue("Tally:DelayMinutes",10),1,1440));

    internal static async Task<string?> BlockReason(ErpDb db, AccountingProfile config, Enquiry enquiry, QuoteCheck check)
    {
        var company = enquiry.CompanyId;
        var entries = db.TallyEntries.AsNoTracking().Where(x => x.CompanyId == company);
        if (company == Guid.Empty) return "Select a company.";
        var now = DateTime.UtcNow;
        var cutoff = now.AddMinutes(-Delay(config));
        var cursor = await entries.SingleOrDefaultAsync(x => x.Kind == "MasterCursor");
        var state = await entries.SingleOrDefaultAsync(x => x.Kind == "State");
        // An expired connector key stops writes, not access to the company's saved records.
        var matchingSource = company == config.GetValue<Guid>("CompanyId") &&
            cursor != null && cursor.Accepted == config.Provider && state?.Accepted == config["Tally:Company"] &&
            !string.IsNullOrWhiteSpace(config["Tally:Company"]);
        if (!matchingSource)
            check.FlagStock("No matching stock snapshot. Using ERP prices only.");
        else
        {
            check.LastSyncUtc = DateTime.SpecifyKind(cursor!.Stamp, DateTimeKind.Utc);
            if (cursor.Stamp < cutoff || cursor.Stamp > now.AddMinutes(2) ||
                state?.Payload != "OK" || state.Stamp < cutoff || !await Paired(db,company,config))
                check.FlagStock("Tally updates are delayed or unavailable. Using the last saved stock and ERP prices.");
        }
        var ids = enquiry.Lines.Select(x => x.ProductId).Distinct().ToArray();
        var items = await entries.Where(x => x.Kind == "Product" && x.TargetId.HasValue && ids.Contains(x.TargetId.Value)).ToListAsync();
        var keys = items.Select(x => x.SourceKey).ToArray();
        var prices = await entries.Where(x => x.Kind == "PriceCheck" && x.Accepted == config.Provider &&
            keys.Contains(x.SourceKey)).ToDictionaryAsync(x => x.SourceKey);
        var approvedSince = now.AddDays(-Math.Clamp(config.GetValue("Tally:PriceDays",30),1,365));
        if (ids.Length == 0) return "Add at least one product.";
        foreach (var group in enquiry.Lines.GroupBy(x => x.ProductId).OrderBy(g => g.Key))
        {
            var product = group.First().Product;
            if (product == null || product.CompanyId != company || !product.IsActive) return "Check the active product.";
            var rows = items.Where(x => x.TargetId == group.Key).ToArray();
            var sku = product.Sku;
            if (product.Price <= 0 || string.IsNullOrWhiteSpace(product.Unit))
                return $"{sku} needs a positive selling price and unit in Products.";
            if (!matchingSource) continue;
            if (rows.Length != 1)
            {
                check.FlagStock($"{sku}: no unique stock link. Using the ERP product and price.");
                continue;
            }
            var item = rows[0];
            var row = Read(item);
            if (row.Unit != product.Unit || row.Name != product.Name)
            {
                check.FlagStock($"{sku}: Tally name or unit differs. Using ERP details without a stock estimate.");
                continue;
            }
            if (item.Accepted != Master(row))
                check.FlagStock($"{sku}: Tally details changed. Verify the saved ERP details.");
            if (row.BalanceMissing || row.Quantity == null)
                check.FlagStock($"{sku}: quantity unknown. Check availability before promising delivery.");
            else
            {
                var requested = group.Sum(x => x.Quantity);
                if (requested > row.Quantity.Value)
                    check.Warnings.Add(new StockShortage(sku, row.Quantity.Value, product.Unit, requested));
            }
            // Products is the admin-maintained price list. A Tally rate never overrides it here.
            if (!prices.TryGetValue(item.SourceKey,out var price) || price.Stamp < approvedSince || price.Stamp > now ||
                JsonSerializer.Deserialize<decimal>(price.Payload) != product.Price)
                check.Notices.Add($"{sku}: verify the ERP selling price. The last Tally price review is missing, old or different.");
        }
        return null;
    }
}
