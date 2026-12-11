using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SIMS.Application.Common;
using SIMS.Application.DTOs.ClaimsHandlers;
using SIMS.Application.Interfaces.Services;

namespace SIMS.API.Controllers;

/// <summary>Claims handlers (TPAs) and their program / carrier / line assignments.</summary>
[ApiController]
[Route("api/v1/claims-handlers")]
[Authorize(Policy = AppPermissions.UnderwritingManage)]
public class ClaimsHandlersController : ControllerBase
{
    private readonly IClaimsHandlerService _service;

    public ClaimsHandlersController(IClaimsHandlerService service) => _service = service;

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] bool includeInactive = true, CancellationToken ct = default)
        => Ok(await _service.GetAllAsync(includeInactive, ct));

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] UpsertClaimsHandlerRequest request, CancellationToken ct)
        => ToResult(await _service.CreateAsync(request, ct));

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpsertClaimsHandlerRequest request, CancellationToken ct)
        => ToResult(await _service.UpdateAsync(id, request, ct));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
        => ToDeleteResult(await _service.DeleteAsync(id, ct));

    [HttpGet("assignments")]
    public async Task<IActionResult> GetAssignments(CancellationToken ct)
        => Ok(await _service.GetAssignmentsAsync(ct));

    [HttpPost("assignments")]
    public async Task<IActionResult> CreateAssignment([FromBody] UpsertClaimsHandlerAssignmentRequest request, CancellationToken ct)
        => ToResult(await _service.CreateAssignmentAsync(request, ct));

    [HttpPut("assignments/{id:guid}")]
    public async Task<IActionResult> UpdateAssignment(Guid id, [FromBody] UpsertClaimsHandlerAssignmentRequest request, CancellationToken ct)
        => ToResult(await _service.UpdateAssignmentAsync(id, request, ct));

    [HttpDelete("assignments/{id:guid}")]
    public async Task<IActionResult> DeleteAssignment(Guid id, CancellationToken ct)
        => ToDeleteResult(await _service.DeleteAssignmentAsync(id, ct));

    private IActionResult ToResult<T>(Result<T> result)
    {
        if (result.IsSuccess) return Ok(result.Value);
        var body = new { result.ErrorCode, result.ErrorMessage };
        return result.ErrorCode == "NOT_FOUND" ? NotFound(body) : BadRequest(body);
    }

    private IActionResult ToDeleteResult(Result<bool> result)
    {
        if (result.IsSuccess) return NoContent();
        var body = new { result.ErrorCode, result.ErrorMessage };
        return result.ErrorCode == "NOT_FOUND" ? NotFound(body) : BadRequest(body);
    }
}
