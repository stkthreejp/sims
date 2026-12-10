using SIMS.Application.Common;
using SIMS.Application.DTOs.Tasks;
using SIMS.Domain.Enums;

namespace SIMS.Application.Interfaces.Services;

public interface ITaskInstanceService
{
    Task<IEnumerable<TaskInstanceListItemDto>> GetQueueAsync(Guid userId);
    Task<IEnumerable<TaskInstanceListItemDto>> GetByEntityAsync(TaskEntityType type, Guid entityId);
    /// <summary>Open, visible tasks with nobody assigned (e.g. no UW/AUW on the record).</summary>
    Task<IEnumerable<TaskInstanceListItemDto>> GetUnassignedAsync();
    Task<IEnumerable<UserDelegationDto>> GetDelegationsAsync(Guid? userId);
    Task<Result<UserDelegationDto>> CreateDelegationAsync(Guid userId, UserDelegationCreateDto dto);
    Task<Result> EndDelegationAsync(Guid id, Guid actorUserId, bool canManageOthers);
    Task<Result<TaskInstanceDto>> GetByIdAsync(Guid id);
    Task<Result<TaskInstanceDto>> UpdateStatusAsync(Guid id, TaskInstanceStatus newStatus, Guid actorUserId, string? notes);
    Task<Result<TaskInstanceDto>> ReassignAsync(Guid id, Guid newUserId, Guid actorUserId);
    Task CancelByEntityAsync(TaskEntityType type, Guid entityId);
    Task<Result<IEnumerable<TaskAuditEntryDto>>> GetAuditAsync(Guid id);
}
