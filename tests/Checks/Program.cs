using MySuccess.Domain;

static void Check(bool passes, string name)
{
    if (!passes) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}
static bool Rejects(Action action)
{
    try { action(); return false; }
    catch (ArgumentOutOfRangeException) { return true; }
}
var quote = Demo.Calculate(new(1000, 500));
Check(quote.Subtotal == 17500 && quote.Tax == 3150 && quote.Total == 20650, "Quote total");
Check(quote.Lines[0].CanPack == 600 && quote.Lines[0].Shortage == 400, "Stock shortage");
Check(Demo.Open(1000, 0, 0) == 1000, "Packing alone leaves balance unchanged");
Check(Demo.Open(1000, 600, 0) == 400, "Partial dispatch");
Check(Demo.Open(1000, 1000, 0) == 0, "Final dispatch");
Check(Rejects(() => Demo.Open(1000, 1000, 1)), "Over-allocation rejected");
Check(Rejects(() => Demo.Calculate(new(-1, 500))), "Negative input rejected");
Check(Rejects(() => Demo.Calculate(new(0, 0))), "Empty quote rejected");

var report = TallyXml.ParseStock("""
    <ENVELOPE><BODY><DATA><COLLECTION>
      <STOCKITEM NAME="M10 bolt"><BASEUNITS>Nos</BASEUNITS><CLOSINGBALANCE> 1,600 Nos</CLOSINGBALANCE></STOCKITEM>
      <STOCKITEM NAME="M12 nut"><BASEUNITS>&#4; Nos</BASEUNITS></STOCKITEM>
    </COLLECTION></DATA></BODY></ENVELOPE>
    """);
Check(report.Items.Count == 1 && report.Items[0].Quantity == 1600, "Tally stock parsed");
Check(report.Skipped == 1, "Missing Tally balance is not zero");
static bool RejectsDtd()
{
    try { TallyXml.ParseStock("<!DOCTYPE x [<!ENTITY a \"b\">]><x>&a;</x>"); return false; }
    catch (System.Xml.XmlException) { return true; }
}
Check(RejectsDtd(), "Tally DTD rejected");
Check(TallyXml.StockRequest("A & B").Contains("A &amp; B"), "Tally company name escaped");

var sheet = new QuoteSheet("Example", "buyer@example.com", new DateOnly(2099,1,1), 18m,
    [new("B", "Bolt", "Nos", 1000, 10), new("N", "Nut", "Nos", 500, 15)]);
Check(sheet.Subtotal == 17500 && sheet.Tax == 3150 && sheet.Total == 20650, "Live quote totals");
Check(new PricedItem("A", "A", "kg", 0.005m, 1m).Amount == 0.01m, "Round half paise up");

var asOf = new DateOnly(2026,12,31);
var export = """
<ENVELOPE><BODY><DATA><COLLECTION>
<STOCKITEM NAME="Test bolt"><GUID>B</GUID><PARENT>Fasteners</PARENT><BASEUNITS>Nos</BASEUNITS>
<CLOSINGBALANCE>600 Nos</CLOSINGBALANCE>
<STANDARDPRICELIST.LIST><DATE>20261201</DATE><RATE>10/Nos</RATE></STANDARDPRICELIST.LIST>
<STANDARDPRICELIST.LIST><DATE>20270101</DATE><RATE>12/Nos</RATE></STANDARDPRICELIST.LIST>
<GODOWNDETAILS.LIST><GODOWNNAME>Main</GODOWNNAME><CLOSINGBALANCE>600 Nos</CLOSINGBALANCE></GODOWNDETAILS.LIST>
</STOCKITEM></COLLECTION></DATA></BODY></ENVELOPE>
""";
var item = TallyXml.ReadMasters(export,false,asOf).Single();
Check(item.Rate == 10 && item.Locations!.Single().Quantity == 600, "Effective rate and warehouse");
foreach (var bad in new[] { export.Replace("600 Nos","600 kg"), export.Replace("600 Nos",""),
    export.Replace("600 Nos","600 Nos garbage"), export.Replace("GUID","MISSING"), "<ENVELOPE><LINEERROR>oops</LINEERROR></ENVELOPE>" })
{
    try { TallyXml.ReadMasters(bad,false,asOf); throw new Exception("Bad data accepted"); }
    catch (InvalidDataException) { Check(true, "Incomplete export blocked"); }
}
var buyers = TallyXml.ReadMasters("<ENVELOPE><COLLECTION><LEDGER><GUID>c1</GUID><NAME>Test</NAME><ADDRESS>Town</ADDRESS><EMAIL>test@example.com</EMAIL></LEDGER></COLLECTION></ENVELOPE>",true,asOf);
Check(buyers.Single().Address == "Town", "Customer ledger");
Check(!TallyXml.ValidRows([item,item],false,asOf),"Duplicate products");
Check(TallyXml.MasterRequest("A & B",true).Contains("A &amp; B"),"Escape company");

Check(TallyXml.ReadMasters(export.Replace("600 Nos", "600.0000 Nos").Replace("10/Nos","10/nos"), false, asOf)
    .Single().Quantity == 600, "Padded decimals and rate unit case");
foreach (var value in new[] { "", "600.0001 Nos", "600 kg" })
{
    try { TallyXml.ReadMasters(export.Replace("600 Nos", value), false, asOf); throw new Exception("Invalid quantity accepted"); }
    catch (InvalidDataException ex)
    {
        Check(ex.Data["MasterCheck"] is string msg && msg.StartsWith("row 1: CLOSINGBALANCE") &&
              !msg.Contains("Test bolt") && !msg.Contains("600"), "Safe stock diagnostic");
    }
}

foreach (var customers in new[] { true, false })
{
    var request = System.Xml.Linq.XDocument.Parse(TallyXml.MasterRequest("A & B", customers));
    var methods = request.Descendants("NATIVEMETHOD").Select(x => x.Value).ToArray();
    Check(methods.Contains("GUID") && methods.Contains("MasterID") &&
        methods.Contains(customers ? "Email" : "ClosingBalance"), "Native master fields");
    var row = customers ? "<LEDGER NAME='Buyer'><GUID>C1</GUID></LEDGER>"
        : "<STOCKITEM NAME='Bolt'><GUID>P1</GUID><BASEUNITS>Nos</BASEUNITS><CLOSINGBALANCE>2 Nos</CLOSINGBALANCE></STOCKITEM>";
    var key = customers ? "C1" : "P1";
    var response = "<ENVELOPE><BODY><DESC><CMPINFO><LEDGER>1</LEDGER><STOCKITEM>1</STOCKITEM></CMPINFO></DESC>"
        + "<DATA><COLLECTION>" + row + "</COLLECTION></DATA></BODY></ENVELOPE>";
    var guid = $"<GUID>{key}</GUID>";
    Check(TallyXml.ReadMasters(response,customers,asOf).Single().Key == key, "Ignore master counters");
    Check(TallyXml.ReadMasters(response.Replace(guid,"").Replace(" NAME=", $" GUID='{key}' NAME="),customers,asOf)
        .Single().Key == key, "Master GUID attribute");
    foreach (var bad in new[] { response.Replace(guid,"<MASTERID>123</MASTERID>"),
        response.Replace(guid,"<GUID> </GUID>"), response.Replace(" NAME=", " GUID='different' NAME=") })
    {
        try { TallyXml.ReadMasters(bad,customers,asOf); throw new Exception("Bad identity accepted"); }
        catch (InvalidDataException ex) { Check(ex.Data["MasterCheck"] is string message &&
            message.Contains("GUID"), "Reject unknown or conflicting identity"); }
    }
}

foreach (var date in new[] { "2026-12-01", "1-Dec-2026" })
    Check(TallyXml.ReadMasters(export.Replace("20261201",date),false,asOf).Single().Rate == 10, "Explicit price date");
foreach (var extra in new[] { "<RATE>99/Nos</RATE>", "<DATE>01/02/26</DATE><RATE>99</RATE>",
    "<DATE>20261201</DATE><RATE>11</RATE>", "<DATE>20261202</DATE><RATE>11/kg</RATE>",
    "<DATE>20261202</DATE><RATE>0</RATE>", "<DATE>20261202</DATE>", "<DATE>20261202</DATE><RATE>2.001</RATE>" })
{
    var xml = export.Replace("</STOCKITEM>", $"<STANDARDPRICELIST.LIST>{extra}</STANDARDPRICELIST.LIST></STOCKITEM>");
    var stock = TallyXml.ReadMasters(xml, false, asOf).Single();
    Check(stock.Quantity == 600 && stock.Rate == null && stock.From == null, "Unverified schedule leaves price unset");
}
var emptyLists = export.Replace("</STOCKITEM>", "<STANDARDPRICELIST.LIST/><GODOWNDETAILS.LIST/></STOCKITEM>");
Check(TallyXml.ReadMasters(emptyLists,false,asOf).Single().Rate == 10, "Empty list placeholders");
var undated = export.Replace("<DATE>20261201</DATE>", "");
Check(TallyXml.ReadMasters(undated,false,asOf).Single().Rate == null, "Undated and future rates omitted");
try { TallyXml.ReadMasters(undated.Replace("600 Nos",""),false,asOf); throw new Exception("Missing quantity accepted"); }
catch (InvalidDataException) { Check(true,"Missing stock still blocked"); }

var retryStock = export.Replace("<CLOSINGBALANCE>600 Nos</CLOSINGBALANCE>", "<MSERPCLOSING>600 Nos</MSERPCLOSING>").Replace("<GODOWNDETAILS.LIST><GODOWNNAME>Main</GODOWNNAME><MSERPCLOSING>600 Nos</MSERPCLOSING></GODOWNDETAILS.LIST>", "");
Check(TallyXml.MasterRequest("Test", false, true).Contains("$$String:$ClosingBalance"), "Explicit stock retry");
Check(TallyXml.ReadMasters(retryStock,false,asOf,true).Single().Quantity == 600, "Tally quantity recheck");
foreach (var invalid in new[] {retryStock.Replace("600 Nos</MSERPCLOSING>", "</MSERPCLOSING>"),
    retryStock.Replace("600 Nos</MSERPCLOSING>", "0 Nos</MSERPCLOSING>"),
    retryStock.Replace("600 Nos</MSERPCLOSING>", "600 kg</MSERPCLOSING>"),
    export.Replace("</STOCKITEM>", "<MSERPCLOSING>2 Nos</MSERPCLOSING></STOCKITEM>")})
{
    try { TallyXml.ReadMasters(invalid,false,asOf,true); throw new Exception("Invalid retry accepted"); }
    catch (InvalidDataException) { Check(true, "Ambiguous stock retry blocked"); }
}

var mixed = "<ENVELOPE><COLLECTION>" + string.Concat(Enumerable.Range(1,18).Select(n =>
    $"<STOCKITEM NAME='Part{n}'><GUID>ID{n}</GUID><BASEUNITS>Nos</BASEUNITS>" +
    (n is 3 or 4 or 5 or 15 or 17 or 18 ? "" : $"<CLOSINGBALANCE>{n-1} Nos</CLOSINGBALANCE>") +
    "</STOCKITEM>")) + "</COLLECTION></ENVELOPE>";
var staged = TallyXml.ReadMasters(mixed, false, asOf, true, true);
Check(staged.Length == 18 && staged.Count(x => x.BalanceMissing && x.Quantity == null) == 6 &&
    staged[0].Quantity == 0 && !staged[0].BalanceMissing, "Six unknown quantities distinct from explicit zero");
Check(!TallyXml.ValidRows([staged[2] with { Quantity = 5 }],false,asOf), "Unknown cannot carry a quantity");
Check(!TallyXml.ValidRows([staged[2] with { BalanceMissing = false }],false,asOf), "Accidental null rejected");

var formattedRetry = mixed.Replace("</STOCKITEM>", "<MSERPCLOSING>display only</MSERPCLOSING></STOCKITEM>");
var checkedRows = TallyXml.ReadMasters(formattedRetry, false, asOf, true, true);
Check(checkedRows.Length == 18 && checkedRows.Count(r => r.BalanceMissing) == 6 &&
    checkedRows.Select(r => r.Quantity).SequenceEqual(staged.Select(r => r.Quantity)),
    "Formatted alternate does not block 12 native balances or change six unknowns");
foreach (var display in new[] { "600 kg", "600.0000Nos", "600 Nos Dr", "not a quantity" })
{
    var native = export.Replace("</STOCKITEM>", $"<MSERPCLOSING>{display}</MSERPCLOSING></STOCKITEM>");
    Check(TallyXml.ReadMasters(native,false,asOf,true,true).Single().Quantity == 600,
        "Native stock preserved on unusable alternate");
    var noNative = retryStock.Replace("600 Nos</MSERPCLOSING>", display + "</MSERPCLOSING>");
    var held = TallyXml.ReadMasters(noNative,false,asOf,true,true).Single();
    Check(held.Quantity == null && held.BalanceMissing, "Unusable alternate alone stays unknown");
}
foreach (var invalidNative in new[] { "600 kg", "599 Nos" })
{
    var invalidResponse = export.Replace("600 Nos",invalidNative)
        .Replace("</STOCKITEM>", "<MSERPCLOSING>600 Nos</MSERPCLOSING></STOCKITEM>");
    try { TallyXml.ReadMasters(invalidResponse,false,asOf,true,true); throw new Exception("Invalid native accepted"); }
    catch (InvalidDataException) { Check(true, "Invalid or conflicting native remains blocked"); }
}

var baseline = new TallyBatch("Test",DateTimeOffset.UtcNow,staged,buyers);
var cutoffUtc = new DateTimeOffset(2027,1,1,20,30,0,TimeSpan.Zero);
Check(SyncIndex.Day(cutoffUtc.AddSeconds(-1)).AddDays(1) == SyncIndex.Day(cutoffUtc), "Daily reconciliation at 02:00 IST");
var manifest = SyncIndex.Masters(baseline);
var reverse = baseline with { Products = staged.Reverse().ToArray(), Captured = baseline.Captured.AddMinutes(1) };
Check(SyncIndex.Masters(reverse).Root() == manifest.Root(), "Checkpoint stable across ordering and time");
var adjusted = staged[0] with { Quantity = 28 };
var patched = SyncIndex.Merge(staged, [adjusted], x => x.Key);
var updated = SyncIndex.Masters(baseline with { Products = patched });
Check(updated.Root() != manifest.Root() && patched.Count(r => updated.Changed("P",r.Key,manifest)) == 1, "Single stock change");
Check(!SyncIndex.Masters(baseline with { Products = staged.Skip(1).ToArray() }).Covers(manifest), "Missing IDs force reconciliation");
try { SyncIndex.Merge(staged,[adjusted,adjusted],x=>x.Key); throw new Exception("Duplicate delta"); }
catch (InvalidDataException) { Check(true,"Duplicate patch blocked"); }
var recipient = new BriefRecipient(Guid.NewGuid(),"Test","Sales","Email","test@example.com","",true,"","","","Daily",false);
var plan = BriefSchedule.Default with {Enabled=true};
var evening = new DateTime(2027,1,2,20,0,0);
Check(plan.Due(recipient,evening).SequenceEqual(["Evening"]), "8 PM default");
Check(!plan.Due(recipient,evening.AddHours(-1)).Any() && !plan.Due(recipient,evening.AddMinutes(30)).Any(), "No early or late sends");
Check(!plan.Due(recipient,evening.AddHours(-7)).Any(), "Midday off by default");
Check(plan.Due(recipient with {Evening="18:00"},evening.AddHours(-2)).Single()=="Evening","Personal override");
Check(!(plan with {Holidays=[DateOnly.FromDateTime(evening)]}).Due(recipient,evening).Any(),"Skip holidays");
Check(!plan.Due(recipient with {Frequency="Weekly"},evening).Any(),"Only first working day");
Check(!plan.Due(recipient with {Enabled=false},evening).Any(),"Disabled recipient");
