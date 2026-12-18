using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SIMS.Application.Interfaces.Services;
using SIMS.Application.Security;

namespace SIMS.API.Controllers.Reports;

/// <summary>Licensing and subjectivity follow-up reports (WS13 / WS13a).</summary>
[ApiController]
[Route("api/v1/reports/compliance")]
[Authorize(Policy = AppPermissions.ReportsView)]
public class ComplianceReportsController : ControllerBase
{
    private readonly IComplianceReportService _reports;
    private readonly IBindRequirementsService _bindRequirements;

    public ComplianceReportsController(IComplianceReportService reports, IBindRequirementsService bindRequirements)
    {
        _reports = reports;
        _bindRequirements = bindRequirements;
    }

    [HttpGet("license-expirations")]
    public async Task<IActionResult> GetLicenseExpirations([FromQuery] int withinDays = 60, CancellationToken ct = default)
        => Ok(await _reports.GetLicenseExpirationsAsync(DateOnly.FromDateTime(DateTime.UtcNow), withinDays, ct));

    [HttpGet("open-subjectivities")]
    public async Task<IActionResult> GetOpenSubjectivities(CancellationToken ct = default)
        => Ok(await _bindRequirements.GetOpenSubjectivitiesReportAsync(DateOnly.FromDateTime(DateTime.UtcNow), ct));
}
