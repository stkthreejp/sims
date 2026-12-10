using SIMS.Application.Interfaces.Services;
using SIMS.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace SIMS.API.Controllers.Admin;

/// <summary>The queue and log of emails sent (or scheduled) by workflow email actions.</summary>
[ApiController]
[Route("api/v1/admin/automated-emails")]
[Authorize(Policy = AppPermissions.AdminSystemManage)]
public class AutomatedEmailsController : ControllerBase
{
    private readonly IAutomatedEmailService _svc;
    public AutomatedEmailsController(IAutomatedEmailService svc) => _svc = svc;

    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] AutomatedEmailStatus? status, [FromQuery] Guid? policyId, [FromQuery] int take = 200)
        => Ok(await _svc.GetAsync(status, policyId, take));

    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id)
    {
        var r = await _svc.CancelAsync(id);
        return r.IsSuccess ? Ok(r.Value) : BadRequest(new { r.ErrorCode, r.ErrorMessage });
    }

    [HttpPost("{id:guid}/retry")]
    public async Task<IActionResult> Retry(Guid id)
    {
        var r = await _svc.RetryAsync(id);
        return r.IsSuccess ? Ok(r.Value) : BadRequest(new { r.ErrorCode, r.ErrorMessage });
    }

    /// <summary>Processes everything that is due now instead of waiting for the background job.</summary>
    [HttpPost("run-due")]
    public async Task<IActionResult> RunDue(CancellationToken ct)
        => Ok(new { processed = await _svc.ProcessDueAsync(DateTime.UtcNow, ct) });
}
