using MySuccess.Domain;

namespace MySuccess.Api;

public class TallyEntry : CompanyRecord
{
    public required string Kind { get; set; }
    public required string SourceKey { get; set; }
    public required string Payload { get; set; }
    public DateTime Stamp { get; set; }
    public int? TargetId { get; set; }
    public string? Accepted { get; set; }
}
