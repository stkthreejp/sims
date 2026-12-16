using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SIMS.Application.DTOs.Notices;
using SIMS.Application.Interfaces.Services;
using SIMS.Application.Security;
using SIMS.Domain.Entities;
using SIMS.Domain.Enums;

namespace SIMS.API.Controllers.Admin;

/// <summary>Statutory minimum notice days per state (WS13). Cancellation and non-renewal notices are checked against these.</summary>
[ApiController]
[Route("api/v1/notice-rules")]
[Authorize]
public class NoticeRequirementRulesController : ControllerBase
{
    private readonly INoticeRequirementRuleService _service;

    public NoticeRequirementRulesController(INoticeRequirementRuleService service) => _service = service;

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] bool includeInactive = false, CancellationToken ct = default)
        => Ok(await _service.GetAllAsync(includeInactive, ct));

    /// <summary>The minimum that applies to a notice, for the cancellation / non-renewal dialogs.</summary>
    [HttpGet("preview")]
    public async Task<IActionResult> Preview(
        [FromQuery] string? state,
        [FromQuery] NoticeRuleType noticeType,
        [FromQuery] PolicyLineOfBusiness lineOfBusiness,
        [FromQuery] string? reasonCode,
        [FromQuery] DateOnly? asOf,
        CancellationToken ct = default)
        => Ok(await _service.PreviewAsync(state, noticeType, lineOfBusiness, reasonCode,
            asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), ct));

    [HttpPost]
    [Authorize(Policy = AppPermissions.AdminSystemManage)]
    public async Task<IActionResult> Create([FromBody] UpsertNoticeRequirementRuleRequest req, CancellationToken ct)
    {
        var result = await _service.CreateAsync(req, ct);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { result.ErrorCode, result.ErrorMessage });
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = AppPermissions.AdminSystemManage)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpsertNoticeRequirementRuleRequest req, CancellationToken ct)
    {
        var result = await _service.UpdateAsync(id, req, ct);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { result.ErrorCode, result.ErrorMessage });
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = AppPermissions.AdminSystemManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _service.DeleteAsync(id, ct);
        return result.IsSuccess ? NoContent() : BadRequest(new { result.ErrorCode, result.ErrorMessage });
    }
}
