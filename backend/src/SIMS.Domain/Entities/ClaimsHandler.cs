namespace SIMS.Domain.Entities;

/// <summary>
/// A claims handler / third-party administrator (TPA). Contact details are kept here once and
/// pulled into proposals and policy documents through Claims.* merge fields.
/// </summary>
public class ClaimsHandler : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? ContactName { get; set; }
    public string? Phone { get; set; }
    public string? TollFreePhone { get; set; }
    public string? Fax { get; set; }
    public string? Email { get; set; }
    public string? Website { get; set; }
    public string? AddressLine1 { get; set; }
    public string? AddressLine2 { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? ZipCode { get; set; }
    public string? ReportingInstructions { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<ClaimsHandlerAssignment> Assignments { get; set; } = new List<ClaimsHandlerAssignment>();
}
