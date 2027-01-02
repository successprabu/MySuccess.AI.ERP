using System.Globalization;
using System.Text;
using MySuccess.Domain;

namespace MySuccess.Api;

// Portable PDF 1.4 using the standard Courier font. Never silently replace unsupported characters.
internal static class QuotePdf
{
    private static string Plain(string s) => s.Replace("\r\n","\n").Replace('\r','\n').Replace('\t',' ')
        .Replace("₹","INR ").Replace('–','-').Replace('—','-').Replace('’',(char)39).Replace('‘',(char)39)
        .Replace('“','"').Replace('”','"').Replace('•','-').Replace('\u00a0',' ');

    private static IEnumerable<string> Details(DocumentDetails? d)
    {
        if (d == null) yield break;
        foreach (var p in new[] { d.Seller, d.Buyer })
        {
            yield return p.Name;
            if (p.Gstin != null) yield return "GSTIN: " + p.Gstin;
            if (p.Email != null) yield return "Email: " + p.Email;
            if (p.Phone != null) yield return "Phone: " + p.Phone;
            if (p.Address != null) yield return "Address: " + p.Address;
        }
        yield return d.Terms;
        yield return d.AdditionalTerms;
    }

    internal static bool Supported(QuoteSheet sheet) =>
        sheet.Items.SelectMany(i => new[] { i.Name, i.Sku, i.Unit }).Append(sheet.Customer).Append(sheet.Recipient ?? "")
            .Concat(Details(sheet.Details)).All(s => Plain(s).All(c => c == '\n' || c is >= ' ' and <= '~'));

    internal static byte[] Render(QuoteRevision revision, QuoteSheet sheet, bool pendingStock = false, bool uncertain = false)
    {
        var culture = CultureInfo.GetCultureInfo("en-IN");
        string Money(decimal n) => n.ToString("N2", culture);
        string Number(decimal n) => n.ToString("0.###", culture);
        string Escape(string s) => s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
        var pages = new List<StringBuilder>();
        var y = 0;
        void Line(string s, int size = 10) =>
            pages[^1].Append($"BT /F {size} Tf 40 {y -= 16} Td ({Escape(s)}) Tj ET\n");
        void Wrap(string s)
        {
            foreach (var line in Plain(s).Split('\n'))
                foreach (var part in line.Chunk(84).DefaultIfEmpty(Array.Empty<char>()))
                {
                    if (y < 60) Page();
                    Line(new string(part));
                }
        }
        void Page()
        {
            pages.Add(new StringBuilder("0.04 0.24 0.33 rg 0 760 595 82 re f 1 1 1 rg\n"));
            y = 812;
            Line($"QUOTATION    Q-{revision.EnquiryId}-R{revision.Revision}                       Page {pages.Count}", 14);
            Line($"Issued {revision.ReviewedUtc!.Value.AddMinutes(330):dd MMM yyyy} IST     Valid through {sheet.ValidUntil:dd MMM yyyy}     INR");
            pages[^1].Append("0.04 0.19 0.27 rg\n");
            y = 750;
        }
        Page();
        if (sheet.Details is {} info)
        {
            void Party(string role, PartyDetails p)
            {
                Wrap(role + p.Name);
                if (p.Gstin != null) Wrap("GSTIN: " + p.Gstin);
                if (p.Email != null) Wrap("Email: " + p.Email);
                if (p.Phone != null) Wrap("Phone: " + p.Phone);
                if (p.Address != null) Wrap("Address: " + p.Address);
                Wrap(new string('-', 84));
            }
            if (info.Seller != new PartyDetails("",null,null,null,null)) Party("From: ", info.Seller);
            Party("Customer: ", info.Buyer);
        }
        else
        {
            Wrap("Customer: " + sheet.Customer);
            Wrap("Email: " + sheet.Recipient);
            Line(new string('-', 84));
        }
        int index = 0;
        foreach (var item in sheet.Items)
        {
            if (y < 195) Page();
            Wrap($"{++index}. {item.Sku} - {item.Name}");
            Wrap($"   {Number(item.Quantity)} {item.Unit} x INR {Money(item.Rate)}");
            Line(("INR " + Money(item.Amount)).PadLeft(84));
            Line(new string('-', 84));
        }
        if (y < 145) Page();
        Line($"Subtotal   INR {Money(sheet.Subtotal)}");
        Line($"Tax ({Number(sheet.TaxPercent)}%)   INR {Money(sheet.Tax)}");
        Line($"TOTAL    INR {Money(sheet.Total)}", 14);
        y -= 10;
        if (pendingStock) Line("Availability subject to replenishment. Delivery is not guaranteed.");
        else if (uncertain) Line("Stock availability and delivery are subject to confirmation.");
        else Line("Stock and delivery dates require separate confirmation.");

        if (sheet.Details is {} d && (d.Terms.Length > 0 || d.AdditionalTerms.Length > 0))
        {
            if (y < 110) Page();
            Wrap("TERMS AND CONDITIONS");
            if (d.Terms.Length > 0) Wrap(d.Terms);
            if (d.AdditionalTerms.Length > 0) Wrap(d.AdditionalTerms);
        }
        var objects = new List<string> {
            "<< /Type /Catalog /Pages 2 0 R >>", "",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier >>"
        };
        var kids = new List<string>();
        foreach (var content in pages)
        {
            kids.Add($"{objects.Count + 1} 0 R");
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F 3 0 R >> >> /Contents {objects.Count + 2} 0 R >>");
            objects.Add($"<< /Length {content.Length} >>\nstream\n{content}endstream");
        }
        objects[1] = $"<< /Type /Pages /Count {pages.Count} /Kids [{string.Join(" ", kids)}] >>";
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        foreach (var obj in objects)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{offsets.Count} 0 obj\n{obj}\nendobj\n");
        }
        int start = pdf.Length;
        pdf.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (int pos in offsets) pdf.Append($"{pos:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }
}
