using SIMS.API.Security;
using SIMS.Application.DTOs.Tasks;
using SIMS.Application.Interfaces.Services;
using SIMS.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace SIMS.API.Controllers;

[ApiController]
[Route("api/v1/tasks")]
[Authorize]
public class TasksController : ControllerBase
{
    private readonly ITaskInstanceService _tasks;

    public TasksController(ITaskInstanceService tasks) => _tasks = tasks;

    private Guid CurrentUserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    /// <summary>My task queue — open tasks assigned to me (including OOO delegations).</summary>
    [HttpGet("my-queue")]
    public async Task<IActionResult> GetMyQueue()
        => Ok(await _tasks.GetQueueAsync(CurrentUserId));

    /// <summary>All tasks on a specific entity (submission, policy, account).</summary>
    [HttpGet("{entityType}/{entityId:guid}")]
    public async Task<IActionResult> GetByEntity(TaskEntityType entityType, Guid entityId)
        => Ok(await _tasks.GetByEntityAsync(entityType, entityId));

    /// <summary>Open tasks with nobody assigned, so someone can pick them up or reassign them.</summary>
    [HttpGet("unassigned")]
    public async Task<IActionResult> GetUnassigned()
        => Ok(await _tasks.GetUnassignedAsync());

    /// <summary>Current and upcoming out-of-office periods. Mine (as away person or delegate) unless I can manage users.</summary>
    [HttpGet("delegations")]
    public async Task<IActionResult> GetDelegations([FromQuery] bool all = false)
        => Ok(await _tasks.GetDelegationsAsync(all && User.HasPermission(AppPermissions.AdminUsersManage) ? null : CurrentUserId));

    [HttpPost("delegations")]
    public async Task<IActionResult> CreateDelegation([FromBody] UserDelegationCreateDto dto)
    {
        var userId = dto.UserId ?? CurrentUserId;
        if (userId != CurrentUserId && !User.HasPermission(AppPermissions.AdminUsersManage))
            return Forbid();

        var result = await _tasks.CreateDelegationAsync(userId, dto);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { result.ErrorCode, result.ErrorMessage });
    }

    [HttpDelete("delegations/{id:guid}")]
    public async Task<IActionResult> EndDelegation(Guid id)
    {
        var result = await _tasks.EndDelegationAsync(id, CurrentUserId, User.HasPermission(AppPermissions.AdminUsersManage));
        if (result.IsSuccess) return NoContent();
        return result.ErrorCode == "FORBIDDEN" ? Forbid() : BadRequest(new { result.ErrorCode, result.ErrorMessage });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var result = await _tasks.GetByIdAsync(id);
        return result.IsSuccess ? Ok(result.Value) : NotFound(new { result.ErrorMessage });
    }

    [HttpPatch("{id:guid}/status")]
    public async Task<IActionResult> UpdateStatus(Guid id, [FromBody] UpdateTaskStatusDto dto)
    {
        var result = await _tasks.UpdateStatusAsync(id, dto.NewStatus, CurrentUserId, dto.Notes);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { result.ErrorCode, result.ErrorMessage });
    }

    [HttpPatch("{id:guid}/reassign")]
    public async Task<IActionResult> Reassign(Guid id, [FromBody] ReassignTaskDto dto)
    {
        var result = await _tasks.ReassignAsync(id, dto.NewUserId, CurrentUserId);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { result.ErrorCode, result.ErrorMessage });
    }

    [HttpGet("{id:guid}/audit")]
    public async Task<IActionResult> GetAudit(Guid id)
    {
        var result = await _tasks.GetAuditAsync(id);
        return result.IsSuccess ? Ok(result.Value) : NotFound(new { result.ErrorMessage });
    }
}
