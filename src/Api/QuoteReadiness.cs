using Microsoft.EntityFrameworkCore;
using MySuccess.Domain;
using System.Text.Json;

namespace MySuccess.Api;

internal record NegativeStock(string Sku, decimal Balance, string Unit, decimal Requested);

public static partial class TallyPilotRoutes
{
    static int Delay(AccountingProfile config) => Math.Min(Age(config), Math.Clamp(config.GetValue("Tally:DelayMinutes",10),1,1440));

    internal static async Task<string?> BlockReason(ErpDb db, AccountingProfile config, Enquiry enquiry, List<NegativeStock> warnings)
    {
        var company = enquiry.CompanyId;
        var entries = db.TallyEntries.AsNoTracking().Where(x => x.CompanyId == company);
        if (company == Guid.Empty || config.GetValue<Guid>("CompanyId") != company || !await Paired(db,company,config))
            return "Connect this company and sync its stock before quoting.";
        var now = DateTime.UtcNow;
        var cutoff = now.AddMinutes(-Delay(config));
        var cursor = await entries.SingleOrDefaultAsync(x => x.Kind == "MasterCursor");
        var state = await entries.SingleOrDefaultAsync(x => x.Kind == "State");
        if (cursor == null || cursor.Accepted != config.Provider || cursor.Stamp < cutoff || cursor.Stamp > now.AddMinutes(2)
            || state?.Payload != "OK" || state.Accepted != config["Tally:Company"] || state.Stamp < cutoff)
            return "Stock is delayed, offline or awaiting a successful sync. Refresh after the next sync.";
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
            if (rows.Length != 1) return $"{sku} needs one approved stock mapping in Tally sync.";
            var item = rows[0];
            var row = Read(item);
            if (row.BalanceMissing || row.Quantity == null) return $"{sku} has an unknown stock balance.";
            if (row.Unit != product.Unit || row.Name != product.Name || item.Accepted != Master(row))
                return $"{sku} changed. Review the stock mapping and price.";
            var requested = group.Sum(x => x.Quantity);
            if (row.Quantity.Value < 0)
                warnings.Add(new NegativeStock(sku, row.Quantity.Value, product.Unit, requested));
            else if (requested > row.Quantity.Value) return $"{sku} has insufficient stock for this enquiry.";
            if (!prices.TryGetValue(item.SourceKey,out var price) || price.Stamp < approvedSince || price.Stamp > now ||
                product.Price <= 0 || JsonSerializer.Deserialize<decimal>(price.Payload) != product.Price)
                return $"{sku} needs a current admin price approval in Tally sync.";
        }
        return null;
    }
}
