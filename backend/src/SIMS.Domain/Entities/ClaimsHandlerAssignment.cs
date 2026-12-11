using SIMS.Domain.Enums;

namespace SIMS.Domain.Entities;

/// <summary>
/// Assigns a claims handler to a program / carrier / line of business / state. Blank scope
/// fields mean "any". The most specific active assignment wins.
/// </summary>
public class ClaimsHandlerAssignment : BaseEntity
{
    public Guid ClaimsHandlerId { get; set; }
    public Guid? ProgramConfigurationId { get; set; }
    public Guid? CarrierId { get; set; }
    public PolicyLineOfBusiness? LineOfBusiness { get; set; }
    public string? State { get; set; }
    public bool IsActive { get; set; } = true;
    public DateOnly? EffectiveDate { get; set; }
    public DateOnly? ExpirationDate { get; set; }
    public string? Notes { get; set; }

    public ClaimsHandler ClaimsHandler { get; set; } = null!;
    public ProgramConfiguration? ProgramConfiguration { get; set; }
    public Carrier? Carrier { get; set; }
}
