using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace MySuccess.Domain;

public record LocationStock(string Name, decimal Quantity);
public record TallyRow(string Key, string Name, string Group, string? Unit = null, decimal? Quantity = null,
    string? Email = null, string? Phone = null, string? Gstin = null, string? Address = null,
    decimal? Rate = null, DateOnly? From = null, LocationStock[]? Locations = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool BalanceMissing = false);
public record TallyBatch(string Company, DateTimeOffset Captured, TallyRow[] Products, TallyRow[] Customers);
public record TallyAttempt(string Company, Guid Run, TallyBatch? Batch, string? Failure, SyncProof? Proof = null);

public static partial class TallyXml
{
    public static string MasterRequest(string company, bool customers, bool retryBalance = false)
    {
        var id = customers ? "MySuccessCustomers" : "MySuccessProducts";
        // Match the finance collection protocol. Request each field explicitly.
        string[] methods = customers
            ? ["Name", "Parent", "GUID", "MasterID", "Email", "LedgerMobile", "LedgerPhone", "PartyGSTIN", "Address"]
            : ["Name", "Parent", "GUID", "MasterID", "BaseUnits", "ClosingBalance",
               "StandardPriceList.Date", "StandardPriceList.Rate", "GodownDetails.GodownName", "GodownDetails.ClosingBalance"];
        var collection = new XElement("COLLECTION", new XAttribute("NAME", id), new XAttribute("ISMODIFY", "No"),
            new XElement("TYPE", customers ? "Ledger" : "StockItem"),
            methods.Select(m => new XElement("NATIVEMETHOD", m)));
        if (customers) collection.Add(new XElement("CHILDOF", "Sundry Debtors"), new XElement("BELONGSTO", "Yes"));
        else if (retryBalance)
        {
            // Ask Tally for a second representation of the same current quantity.
            // A blank must remain blank. Do not convert a missing quantity to a number.
            collection.Add(new XElement("COMPUTE", "MSERPClosing : $$String:$ClosingBalance"));
        }
        return new XElement("ENVELOPE",
            new XElement("HEADER", new XElement("VERSION", 1), new XElement("TALLYREQUEST", "Export"),
                new XElement("TYPE", "Collection"), new XElement("ID", id)),
            new XElement("BODY", new XElement("DESC",
                new XElement("STATICVARIABLES", new XElement("SVEXPORTFORMAT", "$$SysName:XML"),
                    new XElement("SVCURRENTCOMPANY", company)),
                new XElement("TDL", new XElement("TDLMESSAGE", collection))))).ToString(SaveOptions.DisableFormatting);
    }

    private static decimal Balance(string? value, string unit, int row, string field)
    {
        if (string.IsNullOrWhiteSpace(value)) throw Problem(row, field + " missing");
        return ParseQuantity(value, unit) ?? throw Problem(row, field + " format or unit mismatch");
    }

    private static decimal? ParseQuantity(string value, string unit)
    {
        var m = Regex.Match(value.Trim(), @"^(-?(?:[0-9]+|[0-9]{1,3}(?:,[0-9]{3})+|[0-9]{1,2}(?:,[0-9]{2})+,[0-9]{3})(?:\.[0-9]{1,3}0*)?)(?:\s+(.+))?$",
            RegexOptions.None, TimeSpan.FromMilliseconds(250));
        if (!m.Success || (m.Groups[2].Success && !unit.Equals(m.Groups[2].Value, StringComparison.OrdinalIgnoreCase))
            || !decimal.TryParse(m.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var quantity))
            return null;
        return quantity;
    }

    // Only fixed descriptions and ordinals may cross the log boundary.
    static InvalidDataException Problem(int row, string reason)
    {
        var error = new InvalidDataException(reason);
        error.Data["MasterCheck"] = row == 0 ? reason : $"row {row}: {reason}";
        return error;
    }

    // A rate is only a review suggestion. An unknown date may supersede a valid
    // price, so do not fall back to an older rate when the schedule is unclear.
    private static (decimal? Rate, DateOnly? From) StandardPrice(XElement node, string unit, DateOnly today)
    {
        DateOnly? latest = null;
        decimal? candidate = null;
        foreach (var entry in node.Elements("STANDARDPRICELIST.LIST"))
        {
            if (!entry.HasElements && string.IsNullOrWhiteSpace(entry.Value)) continue;
            var dates = entry.Elements("DATE").Take(2).ToArray();
            if (dates.Length != 1 || dates[0].HasElements ||
                !DateOnly.TryParseExact(dates[0].Value.Trim(), ["yyyyMMdd", "yyyy-MM-dd", "d-MMM-yyyy"],
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                return (null, null);
            if (date > today || date < latest) continue;
            if (date == latest) { candidate = null; continue; }
            latest = date;
            candidate = null;
            var rates = entry.Elements("RATE").Take(2).ToArray();
            if (rates.Length != 1 || rates[0].HasElements) continue;
            var parts = rates[0].Value.Split('/', StringSplitOptions.TrimEntries);
            if (parts.Length > 2 || (parts.Length == 2 && !string.Equals(parts[1], unit, StringComparison.OrdinalIgnoreCase)) ||
                !decimal.TryParse(parts[0], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate) ||
                rate <= 0 || rate > 1000000000 || decimal.Round(rate, 2) != rate) continue;
            candidate = rate;
        }
        return (candidate, candidate.HasValue ? latest : null);
    }

    public static TallyRow[] ReadMasters(string xml, bool customers, DateOnly today, bool retryBalance = false, bool stageUnknown = false)
    {
        var names = new NameTable();
        var manager = new XmlNamespaceManager(names);
        manager.AddNamespace("UDF", "urn:mysuccess:tally:udf");
        using var reader = XmlReader.Create(new StringReader(ControlReference().Replace(xml, "")),
            new XmlReaderSettings { NameTable = names, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16000000 }, new XmlParserContext(names, manager, null, XmlSpace.None));
        var doc = XDocument.Load(reader);
        if (doc.Root?.Name != "ENVELOPE" || doc.Descendants("LINEERROR").Any() ||
            doc.Descendants("STATUS").Any(x => x.Value.Trim() == "0"))
            throw Problem(0, "Tally export failed or missing collection");
        // CMPINFO may contain LEDGER and STOCKITEM counters. They are not master records.
        var container = doc.Root.Element("BODY")?.Element("DATA") ?? doc.Root;
        var collections = container.Elements("COLLECTION").Take(2).ToArray();
        if (collections.Length != 1) throw Problem(0, "Expected one master collection");
        var collection = collections[0];
        var tag = customers ? "LEDGER" : "STOCKITEM";
        if (!collection.Elements(tag).Any() && collection.HasElements)
            throw Problem(0, "Unexpected master collection format");
        if (!customers && !stageUnknown)
        {
            var missing = collection.Elements(tag).Select((e, i) => (e, row: i + 1))
                .Where(x => string.IsNullOrWhiteSpace(x.e.Element("CLOSINGBALANCE")?.Value) &&
                    (!retryBalance || string.IsNullOrWhiteSpace(x.e.Element("MSERPCLOSING")?.Value)))
                .Select(x => x.row).ToArray();
            if (missing.Length > 0)
            {
                var error = Problem(missing[0], $"CLOSINGBALANCE missing ({missing.Length} affected, first rows {string.Join(", ", missing.Take(10))})");
                error.Data["RetryBalance"] = true;
                throw error;
            }
        }
        var rows = new List<TallyRow>();
        foreach (var node in collection.Elements(tag))
        {
            int row = rows.Count + 1;
            string? Get(string name) => node.Element(name)?.Value.Trim();
            var identifiers = node.Elements("GUID").Select(x => x.Value)
                .Append(node.Attribute("GUID")?.Value).Select(x => x?.Trim())
                .Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (identifiers.Length == 0)
                throw Problem(row, string.IsNullOrWhiteSpace(Get("MASTERID"))
                    ? "Missing GUID and MasterID" : "Missing GUID (MasterID present)");
            if (identifiers.Length != 1) throw Problem(row, "Conflicting GUIDs");
            var key = identifiers[0]!;
            var name = node.Attribute("NAME")?.Value.Trim() ?? Get("NAME") ?? "";
            var group = Get("PARENT") ?? "";
            if (customers)
            {
                rows.Add(new(key, name, group, Email: Get("EMAIL"), Phone: Get("LEDGERMOBILE") ?? Get("LEDGERPHONE"),
                    Gstin: Get("PARTYGSTIN"), Address: string.Join(", ", node.Descendants("ADDRESS").Select(x => x.Value.Trim()))));
                continue;
            }
            var unit = Get("BASEUNITS") ?? throw Problem(row, "Missing unit");
            var raw = Get("CLOSINGBALANCE");
            if (node.Elements("CLOSINGBALANCE").Skip(1).Any() || (retryBalance && node.Elements("MSERPCLOSING").Skip(1).Any()))
                throw Problem(row, "Duplicate closing quantity");
            var alternate = retryBalance ? Get("MSERPCLOSING") : null;
            // MSERPCLOSING is display text and can contain formatting not present in
            // the native field. Compare only usable values. Never repair invalid native data.
            var fallback = string.IsNullOrWhiteSpace(alternate) ? null : ParseQuantity(alternate, unit);
            decimal? qty;
            if (!string.IsNullOrWhiteSpace(raw))
            {
                qty = Balance(raw, unit, row, "CLOSINGBALANCE");
                if (fallback.HasValue && fallback != qty)
                    throw Problem(row, "Closing quantities disagree");
            }
            else
            {
                qty = fallback == 0 ? null : fallback;
                if (!stageUnknown && qty == null)
                    throw Problem(row, "CLOSINGBALANCE missing or alternate unverified");
            }
            var price = StandardPrice(node, unit, today);
            var locations = qty == null ? null : node.Elements("GODOWNDETAILS.LIST").Where(x => x.HasElements || !string.IsNullOrWhiteSpace(x.Value)).Select(x => new LocationStock(
                x.Element("GODOWNNAME")?.Value.Trim() ?? "", Balance(x.Element("CLOSINGBALANCE")?.Value, unit, row, "Godown CLOSINGBALANCE"))).ToArray();
            rows.Add(new(key, name, group, unit, qty, Rate: price.Rate,
                From: price.From, Locations: locations, BalanceMissing: qty == null));
        }
        if (Validate(rows.ToArray(), customers, today) is { } issue) throw issue;
        return rows.ToArray();
    }

    public static bool ValidRows(TallyRow[]? rows, bool customers, DateOnly today) =>
        Validate(rows, customers, today) == null;

    static InvalidDataException? Validate(TallyRow[]? rows, bool customers, DateOnly today)
    {
        static bool Text(string? s, int max) => !string.IsNullOrWhiteSpace(s) && s.Length <= max && s.Trim() == s;
        static bool Qty(decimal? q) => q is > -1_000_000_000_000m and < 1_000_000_000_000m && decimal.Round(q.Value, 3) == q;
        if (rows == null || rows.Length > 20000) return Problem(0, "Missing collection or over 20000 rows");
        if (!customers && rows.Length == 0) return Problem(0, "No STOCKITEM rows");
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int row = 0;
        foreach (var r in rows)
        {
            row++;
            if (r == null || !Text(r.Key, 100)) return Problem(row, "Invalid GUID");
            if (!Text(r.Name, 200)) return Problem(row, "Invalid name");
            if (!keys.Add(r.Key)) return Problem(row, "Duplicate GUID");
            if (!names.Add(r.Name)) return Problem(row, "Duplicate name");
            if (r.Group == null || r.Group.Length > 200) return Problem(row, "Invalid group");
            if (r.Address?.Length > 1500) return Problem(row, "Address too long");
            if (r.Phone?.Length > 30) return Problem(row, "Phone too long");
            if (r.Gstin?.Length > 15) return Problem(row, "GSTIN too long");
            if (r.Email?.Length > 200) return Problem(row, "Email too long");
            if (customers)
            {
                if (r.BalanceMissing || r.Unit != null || r.Quantity != null || r.Rate != null || r.From != null || r.Locations != null) return Problem(row, "Unexpected customer fields");
                continue;
            }
            if (!Text(r.Unit, 20)) return Problem(row, "Invalid base unit");
            if (r.BalanceMissing)
            {
                if (r.Quantity != null || r.Locations is { Length: > 0 }) return Problem(row, "Conflicting unknown quantity");
            }
            else if (!Qty(r.Quantity)) return Problem(row, "Quantity precision or range");
            if ((r.Rate == null) != (r.From == null) || r.From > today ||
                r.Rate is decimal rate && (rate <= 0 || rate > 1000000000 || decimal.Round(rate, 2) != rate)) return Problem(row, "Invalid selling rate or date");
            if (r.Locations is { Length: > 0 } loc &&
                (loc.Length > 500 || loc.Any(x => x == null || !Text(x.Name, 200) || !Qty(x.Quantity)) ||
                 loc.Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != loc.Length ||
                 loc.Sum(x => x.Quantity) != r.Quantity)) return Problem(row, "Godown names, quantities or totals invalid");
        }
        return null;
    }
}
