using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace MySuccess.Domain;

public record StockItem(string Name, string Unit, decimal Quantity);
public record StockReport(IReadOnlyList<StockItem> Items, int Skipped);

/// <summary>The only request the connector may send to Tally is this fixed export.</summary>
public static partial class TallyXml
{
    public static string StockRequest(string company) => new XElement("ENVELOPE",
        new XElement("HEADER",
            new XElement("VERSION", 1),
            new XElement("TALLYREQUEST", "Export"),
            new XElement("TYPE", "Collection"),
            new XElement("ID", "MySuccessStock")),
        new XElement("BODY", new XElement("DESC",
            new XElement("STATICVARIABLES",
                new XElement("SVEXPORTFORMAT", "$$SysName:XML"),
                new XElement("SVCURRENTCOMPANY", company)),
            new XElement("TDL", new XElement("TDLMESSAGE",
                new XElement("COLLECTION", new XAttribute("NAME", "MySuccessStock"),
                    new XElement("TYPE", "StockItem"),
                    new XElement("FETCH", "Name,BaseUnits,ClosingBalance")))))))
        .ToString(SaveOptions.DisableFormatting);

    public static StockReport ParseStock(string xml)
    {
        // Tally can emit control-character references that XML 1.0 forbids.
        xml = ControlReference().Replace(xml, "");
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using var reader = XmlReader.Create(new StringReader(xml), settings);
        var items = new List<StockItem>();
        var skipped = 0;
        foreach (var node in XDocument.Load(reader).Descendants("STOCKITEM"))
        {
            var name = ((string?)node.Attribute("NAME") ?? (string?)node.Element("NAME"))?.Trim();
            var unit = ((string?)node.Element("BASEUNITS"))?.Trim();
            var match = Quantity().Match((string?)node.Element("CLOSINGBALANCE") ?? "");
            // A missing or unreadable balance is unknown, never zero.
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(unit) || !match.Success ||
                !decimal.TryParse(match.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var quantity))
            {
                skipped++;
                continue;
            }
            items.Add(new(name, unit, quantity));
        }
        return new(items, skipped);
    }

    [GeneratedRegex(@"&#(x0*([0-8BCEF]|1[0-9A-F])|0*([0-8]|1[124-9]|2[0-9]|3[01]));", RegexOptions.IgnoreCase)]
    private static partial Regex ControlReference();

    [GeneratedRegex(@"^\s*-?[\d,]+(\.\d+)?")]
    private static partial Regex Quantity();
}
