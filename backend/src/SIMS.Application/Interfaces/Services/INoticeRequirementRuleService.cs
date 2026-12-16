using SIMS.Application.Common;
using SIMS.Application.DTOs.Notices;
using SIMS.Domain.Entities;
using SIMS.Domain.Enums;

namespace SIMS.Application.Interfaces.Services;

public interface INoticeRequirementRuleService
{
    Task<IReadOnlyList<NoticeRequirementRuleDto>> GetAllAsync(bool includeInactive, CancellationToken ct = default);
    Task<Result<NoticeRequirementRuleDto>> CreateAsync(UpsertNoticeRequirementRuleRequest req, CancellationToken ct = default);
    Task<Result<NoticeRequirementRuleDto>> UpdateAsync(Guid id, UpsertNoticeRequirementRuleRequest req, CancellationToken ct = default);
    Task<Result> DeleteAsync(Guid id, CancellationToken ct = default);
    Task<NoticeRequirementPreviewDto> PreviewAsync(string? stateCode, NoticeRuleType noticeType, PolicyLineOfBusiness lineOfBusiness, string? reasonCode, DateOnly asOf, CancellationToken ct = default);
}
