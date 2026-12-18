using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SIMS.Application.DTOs.Quotes;
using SIMS.Application.Interfaces.Services;
using SIMS.Application.Security;
using SIMS.Domain.Entities;
using System.Security.Claims;

namespace SIMS.API.Controllers;

/// <summary>Bind requirements and subjectivity clearance for a quote (WS13 / WS13a).</summary>
[ApiController]
[Route("api/v1/quotes/{quoteId:guid}")]
[Authorize]
public class SubjectivitiesController : ControllerBase
{
    private readonly IBindRequirementsService _service;

    public SubjectivitiesController(IBindRequirementsService service) => _service = service;

    private Guid CurrentUserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private string CurrentUserName => User.FindFirstValue(ClaimTypes.Name) ?? User.FindFirstValue("name") ?? "Unknown";
    private UserAccessScope CurrentAccess => User.ToBusinessDataAccessScope();

    /// <summary>What would stop this quote binding today (or on <paramref name="bindDate"/>).</summary>
    [HttpGet("bind-requirements")]
    public async Task<IActionResult> GetBindRequirements(Guid quoteId, [FromQuery] DateOnly? bindDate, CancellationToken ct)
    {
        var subjectivities = await _service.GetSubjectivitiesAsync(quoteId, CurrentAccess, ct);
        if (!subjectivities.IsSuccess)
            return NotFound();
        return Ok(await _service.EvaluateAsync(quoteId, bindDate ?? DateOnly.FromDateTime(DateTime.UtcNow), ct));
    }

    [HttpGet("subjectivities")]
    public async Task<IActionResult> GetSubjectivities(Guid quoteId, CancellationToken ct)
    {
        var result = await _service.GetSubjectivitiesAsync(quoteId, CurrentAccess, ct);
        return result.IsSuccess ? Ok(result.Value) : NotFound();
    }

    /// <summary>Clear (or re-open) a subjectivity, add a clearance note, or move its due date. Works before and after bind.</summary>
    [HttpPatch("subjectivities/{subjectivityId:guid}/clearance")]
    [Authorize(Policy = AppPermissions.UnderwritingManage)]
    public async Task<IActionResult> UpdateClearance(Guid quoteId, Guid subjectivityId, [FromBody] UpdateSubjectivityClearanceRequest request, CancellationToken ct)
    {
        var result = await _service.UpdateClearanceAsync(quoteId, subjectivityId, request, CurrentUserId, CurrentUserName, CurrentAccess, ct);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { result.ErrorCode, result.ErrorMessage });
    }
}
