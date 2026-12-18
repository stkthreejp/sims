using Microsoft.EntityFrameworkCore;
using SIMS.Application.DTOs.Reports;
using SIMS.Application.Interfaces.Services;
using SIMS.Domain.Entities;

namespace SIMS.Application.Services;

public class ComplianceReportService : IComplianceReportService
{
    private readonly DbContext _db;

    public ComplianceReportService(DbContext db) => _db = db;

    public async Task<IReadOnlyList<LicenseExpirationRowDto>> GetLicenseExpirationsAsync(DateOnly asOf, int withinDays, CancellationToken ct = default)
    {
        withinDays = Math.Clamp(withinDays, 0, 365);
        var horizon = asOf.AddDays(withinDays);

        var agentDocs = await _db.Set<AgentComplianceDoc>()
            .AsNoTracking()
            .Include(d => d.Agent)
            .Where(d => !d.IsDeleted && !d.Agent.IsDeleted
                && d.ExpirationDate != null && d.ExpirationDate <= horizon
                && (d.DocType == AgentComplianceDocType.StateLicense || d.DocType == AgentComplianceDocType.EOCertificate))
            .ToListAsync(ct);

        var companyLicenses = await _db.Set<CompanyLicense>()
            .AsNoTracking()
            .Where(l => l.IsActive && l.ExpirationDate != null && l.ExpirationDate <= horizon)
            .ToListAsync(ct);

        var rows = agentDocs.Select(d => Row(
                "Agent",
                d.AgentId,
                d.Agent.AgencyName ?? d.Agent.Name,
                d.DocType == AgentComplianceDocType.StateLicense ? "State License" : "E&O Certificate",
                d.LicenseState,
                d.DocType == AgentComplianceDocType.StateLicense ? d.Agent.LicenseNumber : d.EoCarrierName,
                d.ExpirationDate!.Value,
                asOf))
            .Concat(companyLicenses.Select(l => Row(
                "Company", l.Id, l.HolderName, l.LicenseType, l.LicenseState, l.LicenseNumber, l.ExpirationDate!.Value, asOf)));

        return rows
            .OrderBy(r => r.ExpirationDate)
            .ThenBy(r => r.HolderName)
            .ToList();
    }

    private static LicenseExpirationRowDto Row(string source, Guid ownerId, string holder, string type, string? state, string? number, DateOnly expiration, DateOnly asOf)
    {
        var days = expiration.DayNumber - asOf.DayNumber;
        return new LicenseExpirationRowDto(source, ownerId, holder, type, state, number, expiration, days, days < 0 ? "Expired" : "ExpiringSoon");
    }
}
