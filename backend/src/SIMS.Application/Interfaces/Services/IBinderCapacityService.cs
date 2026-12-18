using SIMS.Application.Common;
using SIMS.Application.DTOs.BinderCapacity;

namespace SIMS.Application.Interfaces.Services;

/// <summary>Binding-authority capacity (WS15): limits, utilization and the bind-time guard.</summary>
public interface IBinderCapacityService
{
    Task<IReadOnlyList<BinderCapacityUtilizationDto>> GetUtilizationAsync(bool includeInactive = false, CancellationToken ct = default);
    Task<Result<BinderCapacityUtilizationDto>> GetAsync(Guid id, CancellationToken ct = default);
    Task<Result<BinderCapacityUtilizationDto>> CreateAsync(UpsertBinderCapacityLimitRequest request, CancellationToken ct = default);
    Task<Result<BinderCapacityUtilizationDto>> UpdateAsync(Guid id, UpsertBinderCapacityLimitRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(Guid id, CancellationToken ct = default);

    /// <summary>What binding this quote at the given effective date would do to each applicable limit.</summary>
    Task<Result<BinderCapacityQuoteCheckDto>> CheckQuoteAsync(Guid quoteId, DateOnly effectiveDate, CancellationToken ct = default);

    /// <summary>
    /// Bind-time guard. Passes when every applicable limit stays under its block threshold; otherwise
    /// refers the bind to the authority approval queue (users with authority approval pass).
    /// </summary>
    Task<Result> EnsureBindCapacityAsync(
        Guid quoteId,
        DateOnly effectiveDate,
        IReadOnlyCollection<string> currentUserPermissions,
        Guid currentUserId,
        CancellationToken ct = default);
}
