using SIMS.Domain.Enums;

namespace SIMS.Application.DTOs.ClaimsHandlers;

public record ClaimsHandlerDto(
    Guid Id,
    string Name,
    string? ContactName,
    string? Phone,
    string? TollFreePhone,
    string? Fax,
    string? Email,
    string? Website,
    string? AddressLine1,
    string? AddressLine2,
    string? City,
    string? State,
    string? ZipCode,
    string? ReportingInstructions,
    string? Notes,
    bool IsActive,
    IReadOnlyList<ClaimsHandlerAssignmentDto> Assignments);

public record UpsertClaimsHandlerRequest(
    string Name,
    string? ContactName,
    string? Phone,
    string? TollFreePhone,
    string? Fax,
    string? Email,
    string? Website,
    string? AddressLine1,
    string? AddressLine2,
    string? City,
    string? State,
    string? ZipCode,
    string? ReportingInstructions,
    string? Notes,
    bool IsActive);

public record ClaimsHandlerAssignmentDto(
    Guid Id,
    Guid ClaimsHandlerId,
    string ClaimsHandlerName,
    Guid? ProgramConfigurationId,
    string? ProgramName,
    Guid? CarrierId,
    string? CarrierName,
    PolicyLineOfBusiness? LineOfBusiness,
    string? State,
    bool IsActive,
    DateOnly? EffectiveDate,
    DateOnly? ExpirationDate,
    string? Notes);

public record UpsertClaimsHandlerAssignmentRequest(
    Guid ClaimsHandlerId,
    Guid? ProgramConfigurationId,
    Guid? CarrierId,
    PolicyLineOfBusiness? LineOfBusiness,
    string? State,
    bool IsActive,
    DateOnly? EffectiveDate,
    DateOnly? ExpirationDate,
    string? Notes);
