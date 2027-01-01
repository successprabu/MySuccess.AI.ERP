using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace MySuccess.Domain.Finance;

// Read-only XML adapter based on the tested standalone v0.3 ledger/voucher export.
public record Ledger(string Name, string Parent, decimal? OpeningBalance, decimal? ClosingBalance, string? Guid, long? MasterId, long? AlterId);
public record LedgerEntry(string LedgerName, decimal? Amount);
public record Voucher(string? Guid, long? MasterId, long? AlterId, DateOnly Date, string VoucherNumber, string VoucherType, string PartyLedgerName, string Narration, IReadOnlyList<LedgerEntry> Entries, bool Cancelled = false, bool Optional = false);

public sealed class FinanceReader(HttpClient http)
{
    private static readonly Regex InvalidReference = new(@"&#(x[0-9a-fA-F]+|[0-9]+);", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex InvalidControl = new(@"[\x00-\x08\x0B\x0C\x0E-\x1F]", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string BuildRequest(string company, DateOnly from, DateOnly to, string type)
    {
        var methods = type switch
        {
            "Ledger" => new[] { "Name", "Parent", "OpeningBalance", "ClosingBalance", "GUID", "MasterID", "AlterID" },
            "VoucherIndex" => new[] { "GUID", "AlterID", "Date", "IsCancelled", "IsOptional" },
            "Voucher" => new[] { "GUID", "MasterID", "AlterID", "Date", "VoucherNumber", "VoucherTypeName", "PartyLedgerName", "Narration", "IsCancelled", "IsOptional", "AllLedgerEntries.LedgerName", "AllLedgerEntries.Amount" },
            "Bill" => new[] { "Name", "LedgerName", "Parent", "BillDate", "ClosingBalance" },
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };
        var id = "MySuccess" + type + "Export";
        return new XElement("ENVELOPE",
            new XElement("HEADER", new XElement("VERSION", "1"), new XElement("TALLYREQUEST", "Export"),
                new XElement("TYPE", "Collection"), new XElement("ID", id)),
            new XElement("BODY", new XElement("DESC",
                new XElement("STATICVARIABLES", new XElement("SVCURRENTCOMPANY", company),
                    new XElement("SVFROMDATE", new XAttribute("TYPE", "Date"), from.ToString("d-MMM-yyyy", CultureInfo.InvariantCulture)),
                    new XElement("SVTODATE", new XAttribute("TYPE", "Date"), to.ToString("d-MMM-yyyy", CultureInfo.InvariantCulture)),
                    new XElement("SVEXPORTFORMAT", "$$SysName:XML")),
                new XElement("TDL", new XElement("TDLMESSAGE",
                    new XElement("COLLECTION", new XAttribute("NAME", id), new XAttribute("ISMODIFY", "No"),
                        new XElement("TYPE", type == "VoucherIndex" ? "Voucher" : type), methods.Select(m => new XElement("NATIVEMETHOD", m))))))))
            .ToString(SaveOptions.DisableFormatting);
    }

    public async Task<string> FetchAsync(string company, DateOnly from, DateOnly to, string type, CancellationToken ct)
    {
        using var body = new StringContent(BuildRequest(company, from, to, type), Encoding.UTF8, "text/xml");
        using var response = await http.PostAsync("", body, ct);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new HttpRequestException($"Tally HTTP response: {(int)response.StatusCode}.");
        return await response.Content.ReadAsStringAsync(ct);
    }

    public static XDocument ParseEnvelope(string raw)
    {
        // Tally sometimes emits XML 1.0-invalid character references such as &#4;.
        // Preserve the true raw response separately; remove only disallowed controls.
        var safe = InvalidControl.Replace(InvalidReference.Replace(raw, m =>
        {
            var value = m.Groups[1].Value;
            var hex = value.StartsWith("x", StringComparison.Ordinal);
            if (int.TryParse(hex ? value[1..] : value, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None,
                    CultureInfo.InvariantCulture, out var code) && code < 32 && code >= 0 && code is not (9 or 10 or 13))
                return "";
            return m.Value;
        }), "");
        using var sr = new StringReader(safe.TrimStart('\uFEFF'));
        // Some Tally exports omit xmlns:UDF. Seed just that prefix in the reader's
        // outer scope. Explicit declarations in the document still take precedence.
        var names = new NameTable();
        var namespaces = new XmlNamespaceManager(names);
        namespaces.AddNamespace("UDF", "urn:mysuccess:tally:udf");
        var context = new XmlParserContext(names, namespaces, null, XmlSpace.None);
        using var reader = XmlReader.Create(sr, new XmlReaderSettings
        {
            NameTable = names, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16000000
        }, context);
        var doc = XDocument.Load(reader);
        var root = doc.Root ?? throw new InvalidDataException("XML has no root.");
        var status = root.Element("HEADER")?.Element("STATUS")?.Value.Trim();
        var error = root.Descendants("LINEERROR").FirstOrDefault()?.Value;
        if (root.Name != "ENVELOPE" || status != "1" || !string.IsNullOrWhiteSpace(error))
            throw new InvalidDataException($"Tally export failed (status {status ?? "missing"}): {error ?? root.Value[..Math.Min(160, root.Value.Length)]}");
        return doc;
    }

    static IEnumerable<XElement> Objects(string raw, string tag)
    {
        var doc = ParseEnvelope(raw);
        var collection = doc.Root?.Element("BODY")?.Element("DATA")?.Element("COLLECTION")
            ?? throw new InvalidDataException("Expected BODY/DATA/COLLECTION missing.");
        return collection.Elements(tag);
    }

    static string Field(XElement x, string tag) => x.Element(tag)?.Value.Trim() ?? "";
    static string? Optional(XElement x, string tag) => string.IsNullOrWhiteSpace(Field(x, tag)) ? null : Field(x, tag);
    static decimal? Amount(XElement x, string tag)
    {
        var text = Field(x, tag);
        if (text.Length == 0) return null;
        return decimal.TryParse(text, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)
            ? n : throw new InvalidDataException($"Invalid {tag}: {text}");
    }
    static long? Id(XElement x, string tag)
    {
        var text = Field(x, tag);
        if (text.Length == 0) return null;
        return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? n : throw new InvalidDataException($"Invalid {tag}: {text}");
    }
    static DateOnly Date(XElement x)
    {
        var text = Field(x, "DATE");
        return DateOnly.TryParseExact(text, new[] { "yyyyMMdd", "yyyy-MM-dd", "d-MMM-yyyy", "dd-MMM-yy", "d-MMM-yy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date : throw new InvalidDataException($"Invalid voucher date: {text}");
    }

    public static List<Ledger> ParseLedgers(string raw) => Objects(raw, "LEDGER").Select(x =>
        new Ledger(x.Attribute("NAME")?.Value ?? Field(x, "NAME"), Field(x, "PARENT"),
            Amount(x, "OPENINGBALANCE"), Amount(x, "CLOSINGBALANCE"), Optional(x, "GUID"), Id(x, "MASTERID"), Id(x, "ALTERID"))).ToList();

    public static List<Voucher> ParseVouchers(string raw) => Objects(raw, "VOUCHER").Select(x =>
    {
        // Tally may use either entry list name. Prefer AllLedgerEntries to avoid duplicates.
        var entries = x.Elements("ALLLEDGERENTRIES.LIST").ToList();
        if (entries.Count == 0) entries = x.Elements("LEDGERENTRIES.LIST").ToList();
        return new Voucher(Optional(x, "GUID"), Id(x, "MASTERID"), Id(x, "ALTERID"), Date(x),
            Field(x, "VOUCHERNUMBER"), Field(x, "VOUCHERTYPENAME"), Field(x, "PARTYLEDGERNAME"), Field(x, "NARRATION"),
            entries.Select(e => new LedgerEntry(Field(e, "LEDGERNAME"), Amount(e, "AMOUNT"))).ToList(), Flag(x, "ISCANCELLED"), Flag(x, "ISOPTIONAL"));
    }).ToList();


    static bool Flag(XElement x, string tag) => Field(x, tag).ToUpperInvariant() switch
    {
        "YES" or "TRUE" or "1" => true,
        "" or "NO" or "FALSE" or "0" => false,
        _ => throw new InvalidDataException("Unrecognized voucher status.")
    };

    public static Bill[] ParseBills(string xml) => Objects(xml, "BILL").Select(x =>
        new Bill(Optional(x, "LEDGERNAME") ?? Field(x, "PARENT"), Field(x, "NAME"), Field(x, "BILLDATE"),
            Amount(x, "CLOSINGBALANCE"))).ToArray();
}
