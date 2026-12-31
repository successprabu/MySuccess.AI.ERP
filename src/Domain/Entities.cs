namespace MySuccess.Domain;

/// <summary>Every business record belongs to one company.</summary>
public abstract class CompanyRecord
{
    public int Id { get; set; }
    public Guid CompanyId { get; set; }
}

public class Customer : CompanyRecord
{
    public required string Name { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Gstin { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Product : CompanyRecord
{
    public required string Sku { get; set; }
    public required string Name { get; set; }
    public required string Unit { get; set; }
    public decimal Price { get; set; }
    public bool IsActive { get; set; } = true;
}

public enum EnquiryStatus { Review, Open, Quoted, Closed }

public class Enquiry : CompanyRecord
{
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public required string Source { get; set; }
    public required string EventId { get; set; }
    public EnquiryStatus Status { get; set; } = EnquiryStatus.Review;
    public DateOnly? RequiredBy { get; set; }
    public string? Notes { get; set; }
    public DateTime ReceivedAtUtc { get; set; }
    public List<EnquiryLine> Lines { get; set; } = [];
}

public class EnquiryLine
{
    public int Id { get; set; }
    public int EnquiryId { get; set; }
    public int ProductId { get; set; }
    public Product? Product { get; set; }
    public decimal Quantity { get; set; }
}

/// <summary>Read-only copy of stock reported by Tally. Never written back.</summary>
public class TallyStock : CompanyRecord
{
    public required string Name { get; set; }
    public required string Unit { get; set; }
    public decimal Quantity { get; set; }
    public DateTime SyncedAtUtc { get; set; }
}
