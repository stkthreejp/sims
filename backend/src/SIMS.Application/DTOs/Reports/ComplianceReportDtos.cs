namespace SIMS.Application.DTOs.Reports;

/// <param name="Source">Agent or Company.</param>
/// <param name="LicenseType">State License, E&amp;O Certificate, or the company license type.</param>
/// <param name="Status">Expired or ExpiringSoon.</param>
public record LicenseExpirationRowDto(
    string Source,
    Guid OwnerId,
    string HolderName,
    string LicenseType,
    string? LicenseState,
    string? LicenseNumber,
    DateOnly ExpirationDate,
    int DaysUntilExpiration,
    string Status);
