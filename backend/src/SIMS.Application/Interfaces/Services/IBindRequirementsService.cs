using SIMS.Application.Common;
using SIMS.Application.DTOs.Quotes;
using SIMS.Application.Security;
using SIMS.Domain.Entities;

namespace SIMS.Application.Interfaces.Services;

/// <summary>
/// Bind-integrity checks (WS13 / WS13a): Bind-stage blocker checklist items and Required quote
/// conditions (subjectivities), the agent's license for the risk state, and the surplus-lines
/// broker license. Also tracks subjectivities after bind until they are cleared.
/// </summary>
public interface IBindRequirementsService
{
    Task<BindRequirementsDto> EvaluateAsync(Guid quoteId, DateOnly bindDate, CancellationToken ct = default);

    /// <summary>Gives open subjectivities a due date at bind and returns how many are open and the earliest due date.</summary>
    Task<(int OpenCount, DateOnly? EarliestDueDate)> StampOpenSubjectivitiesAtBindAsync(Guid quoteId, DateOnly bindDate, CancellationToken ct = default);

    Task<Result<List<SubjectivityDto>>> GetSubjectivitiesAsync(Guid quoteId, UserAccessScope access, CancellationToken ct = default);
    Task<Result<SubjectivityDto>> UpdateClearanceAsync(Guid quoteId, Guid subjectivityId, UpdateSubjectivityClearanceRequest request, Guid userId, string userName, UserAccessScope access, CancellationToken ct = default);
    Task<IReadOnlyList<OpenSubjectivityReportRowDto>> GetOpenSubjectivitiesReportAsync(DateOnly asOf, CancellationToken ct = default);
    Task<int> CountOpenSubjectivitiesAsync(Guid quoteId, CancellationToken ct = default);
}
