using SIMS.Application.Common;
using SIMS.Application.DTOs.ClaimsHandlers;
using SIMS.Domain.Entities;
using SIMS.Domain.Enums;

namespace SIMS.Application.Interfaces.Services;

public interface IClaimsHandlerService
{
    Task<IReadOnlyList<ClaimsHandlerDto>> GetAllAsync(bool includeInactive = false, CancellationToken ct = default);
    Task<Result<ClaimsHandlerDto>> CreateAsync(UpsertClaimsHandlerRequest request, CancellationToken ct = default);
    Task<Result<ClaimsHandlerDto>> UpdateAsync(Guid id, UpsertClaimsHandlerRequest request, CancellationToken ct = default);
    Task<Result<bool>> DeleteAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<ClaimsHandlerAssignmentDto>> GetAssignmentsAsync(CancellationToken ct = default);
    Task<Result<ClaimsHandlerAssignmentDto>> CreateAssignmentAsync(UpsertClaimsHandlerAssignmentRequest request, CancellationToken ct = default);
    Task<Result<ClaimsHandlerAssignmentDto>> UpdateAssignmentAsync(Guid id, UpsertClaimsHandlerAssignmentRequest request, CancellationToken ct = default);
    Task<Result<bool>> DeleteAssignmentAsync(Guid id, CancellationToken ct = default);

    /// <summary>Most specific active claims handler for the program / carrier / line / state on the given date.</summary>
    Task<ClaimsHandler?> ResolveAsync(Guid? programId, Guid carrierId, PolicyLineOfBusiness lineOfBusiness, string? state, DateOnly asOf, CancellationToken ct = default);
}
