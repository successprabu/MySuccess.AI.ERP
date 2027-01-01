using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

try
{
    if (args.Length == 1 && args[0] == "--self-test")
    {
        Connector.SelfTest();
        return 0;
    }
    if (args.Length == 2 && args[0] == "--parse-vouchers")
    {
        var rows = Connector.ParseVouchers(await File.ReadAllTextAsync(args[1]));
        Console.WriteLine($"Parsed {rows.Count} vouchers offline. No files changed.");
        return 0;
    }
    if (args.Length == 2 && args[0] == "--parse-ledgers")
    {
        var result = Connector.ParseLedgers(await File.ReadAllTextAsync(args[1]));
        Console.WriteLine(JsonSerializer.Serialize(result, Connector.Json));
        Console.Error.WriteLine($"Parsed {result.Count} ledgers.");
        return 0;
    }

    if (args.Length != 0 && args.Length != 3 && args.Length != 4)
        throw new ArgumentException("Usage: dotnet run -- [company yyyy-MM-dd yyyy-MM-dd [outputFolder]]");

    var company = args.Length == 0 ? "Bhrama Enterprises" : args[0];
    var from = DateOnly.ParseExact(args.Length == 0 ? "2025-04-01" : args[1], "yyyy-MM-dd", CultureInfo.InvariantCulture);
    var to = DateOnly.ParseExact(args.Length == 0 ? "2026-03-31" : args[2], "yyyy-MM-dd", CultureInfo.InvariantCulture);
    if (from > to) throw new ArgumentException("From date must not exceed To date.");
    var baseFolder = args.Length == 4 ? args[3] : "exports";
    var output = Path.Combine(baseFolder, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(output);

    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
    using var handler = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false };
    using var http = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:9000/"), Timeout = TimeSpan.FromSeconds(90) };
    var connector = new Connector(http);
    Console.WriteLine($"Read-only export: {company} | {from:yyyy-MM-dd} to {to:yyyy-MM-dd}");
    var ledgersXml = await connector.FetchAsync(company, from, to, "Ledger", cts.Token);
    await File.WriteAllTextAsync(Path.Combine(output, "ledgers.raw.xml"), ledgersXml, cts.Token);
    var ledgers = Connector.ParseLedgers(ledgersXml);
    if (ledgers.Count == 0) throw new InvalidDataException("No ledgers returned. Verify that the selected company is loaded.");
    await Connector.SaveAsync(output, "ledgers.json", ledgers, cts.Token);
    Console.WriteLine($"Ledgers: {ledgers.Count}");

    var vouchersXml = await connector.FetchAsync(company, from, to, "Voucher", cts.Token);
    await File.WriteAllTextAsync(Path.Combine(output, "vouchers.raw.xml"), vouchersXml, cts.Token);
    var vouchers = Connector.ParseVouchers(vouchersXml);
    if (vouchers.Any(v => v.Date < from || v.Date > to))
        throw new InvalidDataException("Tally returned vouchers outside requested dates; no voucher JSON saved.");
    await Connector.SaveAsync(output, "vouchers.json", vouchers, cts.Token);
    Console.WriteLine($"Vouchers: {vouchers.Count}");
    foreach (var group in vouchers.GroupBy(x => x.VoucherType).OrderBy(x => x.Key))
        Console.WriteLine($"  {group.Key}: {group.Count()}");
    var summary = new { Company = company, From = from, To = to, LedgerCount = ledgers.Count, VoucherCount = vouchers.Count,
        MissingLedgerClosingBalances = ledgers.Count(x => x.ClosingBalance is null),
        VouchersWithoutLedgerEntries = vouchers.Count(x => x.Entries.Count == 0),
        VouchersWithoutGuid = vouchers.Count(x => string.IsNullOrWhiteSpace(x.Guid)),
        VoucherTypeCounts = vouchers.GroupBy(x => x.VoucherType).ToDictionary(x => x.Key, x => x.Count()),
        CompletedUtc = DateTimeOffset.UtcNow, Mode = "ReadOnlyLocalExport" };
    await Connector.SaveAsync(output, "summary.json", summary, cts.Token);
    Console.WriteLine($"Export folder: {Path.GetFullPath(output)}");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Export failed: {ex.Message}");
    if (ex is HttpRequestException or TaskCanceledException)
        Console.Error.WriteLine("Check the loaded Tally company and local port 9000.");
    if (ex is XmlException)
        Console.Error.WriteLine("Keep the original XML locally for troubleshooting. Do not upload private records.");
    return 1;
}

record Ledger(string Name, string Parent, decimal? OpeningBalance, decimal? ClosingBalance, string? Guid, long? MasterId, long? AlterId);
record LedgerEntry(string LedgerName, decimal? Amount);
record Voucher(string? Guid, long? MasterId, long? AlterId, DateOnly Date, string VoucherNumber, string VoucherType, string PartyLedgerName, string Narration, IReadOnlyList<LedgerEntry> Entries);

sealed class Connector(HttpClient http)
{
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly Regex InvalidReference = new(@"&#(x[0-9a-fA-F]+|[0-9]+);", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex InvalidControl = new(@"[\x00-\x08\x0B\x0C\x0E-\x1F]", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string BuildRequest(string company, DateOnly from, DateOnly to, string type)
    {
        var methods = type switch
        {
            "Ledger" => new[] { "Name", "Parent", "OpeningBalance", "ClosingBalance", "GUID", "MasterID", "AlterID" },
            "Voucher" => new[] { "GUID", "MasterID", "AlterID", "Date", "VoucherNumber", "VoucherTypeName", "PartyLedgerName", "Narration", "AllLedgerEntries.LedgerName", "AllLedgerEntries.Amount" },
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
                        new XElement("TYPE", type), methods.Select(m => new XElement("NATIVEMETHOD", m))))))))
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
            NameTable = names, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null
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
            entries.Select(e => new LedgerEntry(Field(e, "LEDGERNAME"), Amount(e, "AMOUNT"))).ToList());
    }).ToList();

    public static Task SaveAsync<T>(string output, string filename, T data, CancellationToken ct) =>
        File.WriteAllTextAsync(Path.Combine(output, filename), JsonSerializer.Serialize(data, Json), ct);

    public static void SelfTest()
    {
        static string Wrap(string x) => "<ENVELOPE><HEADER><STATUS>1</STATUS></HEADER><BODY><DATA><COLLECTION>" + x + "</COLLECTION></DATA></BODY></ENVELOPE>";
        static void Check(bool ok, string test) { if (!ok) throw new Exception("Self-test failed: " + test); Console.WriteLine("PASS " + test); }
        var ledger = ParseLedgers(Wrap("<LEDGER NAME=\"A &amp; B\"><PARENT>&#4; Primary</PARENT><OPENINGBALANCE>-12.50</OPENINGBALANCE><CLOSINGBALANCE/></LEDGER>")).Single();
        Check(ledger.Name == "A & B" && ledger.Parent == "Primary" && ledger.OpeningBalance == -12.50m && ledger.ClosingBalance is null, "ledger parsing, signs, empty amount, control reference");
        var voucher = ParseVouchers(Wrap("<VOUCHER><GUID>test</GUID><DATE>20250401</DATE><VOUCHERTYPENAME>Sales</VOUCHERTYPENAME><VOUCHERNUMBER>1</VOUCHERNUMBER><ALLLEDGERENTRIES.LIST><LEDGERNAME>A</LEDGERNAME><AMOUNT>-50</AMOUNT></ALLLEDGERENTRIES.LIST><ALLLEDGERENTRIES.LIST><LEDGERNAME>Sales</LEDGERNAME><AMOUNT>50</AMOUNT></ALLLEDGERENTRIES.LIST></VOUCHER>")).Single();
        Check(voucher.Date == new DateOnly(2025, 4, 1) && voucher.Entries.Count == 2 && voucher.Entries.Sum(e => e.Amount) == 0, "voucher date and balanced entries");
        var sample = Wrap("<VOUCHER UDF:FLAG=\"yes\"><UDF:DATE>ignore</UDF:DATE><DATE>20250401</DATE>" +
            "<UDF:CUSTOM.LIST><UDF:CUSTOM>ABC</UDF:CUSTOM></UDF:CUSTOM.LIST>" +
            "<LEDGERENTRIES.LIST><LEDGERNAME>Test</LEDGERNAME><UDF:AMOUNT>99</UDF:AMOUNT>" +
            "<AMOUNT>-15</AMOUNT></LEDGERENTRIES.LIST></VOUCHER>");
        var parsed = ParseVouchers("<?xml version=\"1.0\"?>" + sample).Single();
        Check(parsed.Date == new DateOnly(2025, 4, 1) && parsed.Entries.Single().Amount == -15,
            "undeclared UDF prefix and isolated custom fields");
        var declared = ParseEnvelope(sample.Replace("<ENVELOPE>", "<ENVELOPE xmlns:UDF=\"urn:existing\">"));
        Check(declared.Descendants(XName.Get("CUSTOM", "urn:existing")).Single().Value == "ABC",
            "explicit UDF namespace preserved");
        foreach (var invalid in new[] { sample.Replace("UDF:", "UNKNOWN:"), "<!DOCTYPE ENVELOPE>" + sample })
        {
            try { ParseEnvelope(invalid); throw new Exception("Invalid XML accepted."); }
            catch (XmlException) { Console.WriteLine("PASS unknown prefix or DTD rejected"); }
        }
        var request = XDocument.Parse(BuildRequest("A & B", new(2025, 4, 1), new(2026, 3, 31), "Ledger"));
        Check(request.Descendants("SVCURRENTCOMPANY").Single().Value == "A & B" && request.Descendants("TALLYREQUEST").Single().Value == "Export", "XML escaping and read-only request");
        try { ParseLedgers("<ENVELOPE><HEADER><STATUS>0</STATUS></HEADER></ENVELOPE>"); throw new Exception("Failure status accepted."); }
        catch (InvalidDataException) { Console.WriteLine("PASS failed Tally response rejected"); }
    }
}
