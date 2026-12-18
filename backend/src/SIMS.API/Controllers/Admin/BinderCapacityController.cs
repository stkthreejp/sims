using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SIMS.Application.DTOs.BinderCapacity;
using SIMS.Application.Interfaces.Services;

namespace SIMS.API.Controllers.Admin;

/// <summary>Binding-authority capacity limits (WS15). Utilization reads are on the reports surface too.</summary>
[ApiController]
[Route("api/v1/admin/binder-capacity")]
[Authorize(Policy = AppPermissions.AdminSystemManage)]
public class BinderCapacityController : ControllerBase
{
    private readonly IBinderCapacityService _service;

    public BinderCapacityController(IBinderCapacityService service) => _service = service;

    [HttpGet("limits")]
    public async Task<IActionResult> Get([FromQuery] bool includeInactive = true, CancellationToken ct = default)
        => Ok(await _service.GetUtilizationAsync(includeInactive, ct));

    [HttpGet("limits/{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var result = await _service.GetAsync(id, ct);
        return result.IsSuccess ? Ok(result.Value) : NotFound(new { result.ErrorCode, result.ErrorMessage });
    }

    [HttpPost("limits")]
    public async Task<IActionResult> Create([FromBody] UpsertBinderCapacityLimitRequest request, CancellationToken ct)
    {
        var result = await _service.CreateAsync(request, ct);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { result.ErrorCode, result.ErrorMessage });
    }

    [HttpPut("limits/{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpsertBinderCapacityLimitRequest request, CancellationToken ct)
    {
        var result = await _service.UpdateAsync(id, request, ct);
        if (result.IsSuccess) return Ok(result.Value);
        return result.ErrorCode == "BINDER_CAPACITY_LIMIT_NOT_FOUND"
            ? NotFound(new { result.ErrorCode, result.ErrorMessage })
            : BadRequest(new { result.ErrorCode, result.ErrorMessage });
    }

    [HttpDelete("limits/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _service.DeleteAsync(id, ct);
        return result.IsSuccess ? NoContent() : NotFound(new { result.ErrorCode, result.ErrorMessage });
    }
}
