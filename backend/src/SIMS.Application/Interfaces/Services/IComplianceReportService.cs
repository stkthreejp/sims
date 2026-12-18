using SIMS.Application.DTOs.Reports;

namespace SIMS.Application.Interfaces.Services;

public interface IComplianceReportService
{
    /// <summary>Agent state licenses, agent E&amp;O certificates and company (SL broker) licenses that are expired or expire within <paramref name="withinDays"/>.</summary>
    Task<IReadOnlyList<LicenseExpirationRowDto>> GetLicenseExpirationsAsync(DateOnly asOf, int withinDays, CancellationToken ct = default);
}
