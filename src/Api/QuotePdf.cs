using System.Globalization;
using System.Text;
using MySuccess.Domain;

namespace MySuccess.Api;

// Portable PDF 1.4 using the standard Courier font. Never silently replace unsupported characters.
internal static class QuotePdf
{
    internal static bool Supported(QuoteSheet sheet) =>
        sheet.Items.SelectMany(i => new[] { i.Name, i.Sku, i.Unit }).Append(sheet.Customer).Append(sheet.Recipient ?? "")
            .All(s => s.All(c => c is >= ' ' and <= '~'));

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
            foreach (var part in s.Chunk(84)) Line(new string(part));
        }
        void Page()
        {
            pages.Add(new StringBuilder("0.04 0.24 0.33 rg 0 760 595 82 re f 1 1 1 rg\n"));
            y = 812;
            Line($"QUOTATION    Q-{revision.EnquiryId}-R{revision.Revision}                       Page {pages.Count}", 14);
            Line($"Issued {revision.ReviewedUtc!.Value.AddMinutes(330):dd MMM yyyy} IST     Valid through {sheet.ValidUntil:dd MMM yyyy}     INR");
            pages[^1].Append("0.04 0.19 0.27 rg\n");
            y = 750;
            Wrap("Customer: " + sheet.Customer);
            Wrap("Email: " + sheet.Recipient);
            Line(new string('-', 84));
        }
        Page();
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
