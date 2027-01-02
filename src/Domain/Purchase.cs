namespace MySuccess.Domain;

// Suggestions never supply customer identity, approval or a company identifier.
public record SuggestedLine(string? Sku, string? Unit, decimal? Quantity, decimal? Rate);
public record PurchaseHint(string? Number, string? Reference, string? Buyer, DateOnly? OrderDate,
    DateOnly? Delivery, decimal? Tax, string? Address, string? Terms, SuggestedLine[]? Items);
public record PurchaseLine(string Sku, string Unit, decimal Quantity, decimal Rate);
public record Purchase(int QuoteId, string Reference, string Number, string Buyer, DateOnly OrderDate,
    DateOnly? Delivery, decimal Tax, string? Address, string? Terms, PurchaseLine[] Items,
    int? MailId = null, string? ExtraTerms = null, string? DocumentHash = null);
public record OrderCheck(string[] Errors, string[] Differences, string[] Notes, decimal Subtotal, decimal Tax, decimal Total);
public record PurchaseRecord(int CustomerId, int EnquiryId, Purchase Po, QuoteSheet Quote, OrderCheck Check,
    string PoDefaults, string SalesTerms, string? Reason, Guid EnteredBy, DateTime EnteredUtc,
    Guid? ReviewedBy = null, DateTime? ReviewedUtc = null, string? ReviewNote = null);

public static class OrderRules
{
    public static string Terms(QuoteSheet quote) => string.Join("\n\n",
        new[]{quote.Details?.Terms,quote.Details?.AdditionalTerms}.Where(x=>!string.IsNullOrWhiteSpace(x)));

    public static decimal Used(IEnumerable<PurchaseLine> previous,string sku) =>
        previous.Where(x=>string.Equals(x.Sku,sku,StringComparison.OrdinalIgnoreCase)).Sum(x=>x.Quantity);

    public static OrderCheck Compare(Purchase po, QuoteSheet quote, string reference,
        DateOnly? required, DateOnly today, PurchaseLine[] previous)
    {
        List<string> errors=[], differences=[], notes=[];
        static bool Same(string? a,string? b)=>string.Equals((a??"").Trim().ReplaceLineEndings("\n"),
            (b??"").Trim().ReplaceLineEndings("\n"),StringComparison.OrdinalIgnoreCase);
        if (!Same(po.Reference,reference)) errors.Add($"Expected quotation {reference}.");
        if (!Same(po.Buyer,quote.Customer)) errors.Add($"Confirm the buyer. Quotation is for {quote.Customer}.");
        if (quote.ValidUntil<today || po.OrderDate>quote.ValidUntil) errors.Add("Quotation expired. Select a valid revision.");
        if (po.OrderDate==default || po.OrderDate>today || po.Delivery<po.OrderDate)
            errors.Add("Check the order and delivery dates.");
        if (po.Delivery!=required) differences.Add($"Requested delivery differs from the enquiry ({required?.ToString("yyyy-MM-dd")??"unspecified"}).");
        if (!Same(po.Address,quote.Details?.Buyer.Address)) differences.Add("Delivery address differs from the quoted billing address.");
        if (!Same(po.Terms,Terms(quote))) differences.Add("Customer terms differ from the quotation.");
        if (po.Tax is <0 or >100 || decimal.Round(po.Tax,2)!=po.Tax) errors.Add("Enter GST from 0 to 100 with up to two decimals.");
        else if (po.Tax!=quote.TaxPercent) differences.Add($"Quoted GST {quote.TaxPercent}% vs PO {po.Tax}%.");
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        decimal subtotal=0;
        foreach (var line in po.Items)
        {
            if (line==null || string.IsNullOrWhiteSpace(line.Sku) || !seen.Add(line.Sku.Trim()))
            { errors.Add("Each line needs a distinct SKU."); continue; }
            var matches=quote.Items.Where(i=>Same(i.Sku,line.Sku)).ToArray();
            if(matches.Length!=1){errors.Add($"{line.Sku} does not uniquely match a quoted SKU.");continue;}
            var item=matches[0];
            if (!Same(item.Unit,line.Unit)) errors.Add($"{item.Sku} needs the quoted unit {item.Unit}.");
            if (line.Quantity is <=0 or >1000000000 || decimal.Round(line.Quantity,3)!=line.Quantity ||
                line.Rate is <=0 or >1000000000 || decimal.Round(line.Rate,3)!=line.Rate ||
                QuoteSheet.Round(line.Quantity*line.Rate)<=0)
            { errors.Add($"{item.Sku} needs a positive quantity and rate with up to three decimals.");continue; }
            var available=item.Quantity-Used(previous,item.Sku);
            if (line.Quantity>available) errors.Add($"{item.Sku} exceeds the remaining {available:0.###} {item.Unit}.");
            else if (line.Quantity<available) notes.Add($"Partial order. {available-line.Quantity:0.###} {item.Unit} of {item.Sku} remain.");
            if (line.Rate!=item.Rate) differences.Add($"{item.Sku} quoted at INR {item.Rate:0.###}, PO rate INR {line.Rate:0.###}.");
            subtotal+=QuoteSheet.Round(line.Quantity*line.Rate);
        }
        foreach(var item in quote.Items.Where(x=>!seen.Contains(x.Sku) && Used(previous,x.Sku)<x.Quantity))
            notes.Add($"{item.Sku} is omitted from this partial order.");
        var tax=po.Tax is >=0 and <=100 ? QuoteSheet.Round(subtotal*po.Tax/100) : 0;
        return new(errors.ToArray(),differences.ToArray(),notes.ToArray(),subtotal,tax,subtotal+tax);
    }
}
