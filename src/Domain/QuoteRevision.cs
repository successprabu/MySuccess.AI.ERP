namespace MySuccess.Domain;

public class QuoteRevision : CompanyRecord
{
    public int EnquiryId { get; set; }
    public int Revision { get; set; }
    public required string Snapshot { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime CreatedUtc { get; set; }
    public Guid? ReviewedBy { get; set; }
    public DateTime? ReviewedUtc { get; set; }
    public bool? Approved { get; set; }
}

public record PricedItem(string Sku, string Name, string Unit, decimal Quantity, decimal Rate)
{
    public decimal Amount => QuoteSheet.Round(Quantity * Rate);
}

public record PartyDetails(string Name, string? Email, string? Phone, string? Gstin, string? Address);
public record DocumentDetails(PartyDetails Seller, PartyDetails Buyer, string Terms, string AdditionalTerms);

public record QuoteSheet(string Customer, string? Recipient, DateOnly ValidUntil, decimal TaxPercent, PricedItem[] Items)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DocumentDetails? Details { get; init; }
    public static decimal Round(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
    public decimal Subtotal => Items.Sum(i => i.Amount);
    public decimal Tax => Round(Subtotal * TaxPercent / 100m);
    public decimal Total => Subtotal + Tax;
}
