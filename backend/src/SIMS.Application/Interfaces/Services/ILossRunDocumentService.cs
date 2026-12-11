using SIMS.Application.Common;
using SIMS.Application.DTOs.Claims;

namespace SIMS.Application.Interfaces.Services;

/// <summary>
/// Renders a policy loss run through a Doc Library "Loss Run" template (Policy entity,
/// document kind) and stores the PDF on the policy's documents.
/// </summary>
public interface ILossRunDocumentService
{
    /// <param name="templateId">A specific template; when null, the active Policy template whose name contains "Loss Run".</param>
    Task<Result<GeneratedDocumentDto>> GenerateLossRunAsync(
        Guid policyId, LossRunDto run, Guid? templateId, Guid userId, CancellationToken ct = default);
}
