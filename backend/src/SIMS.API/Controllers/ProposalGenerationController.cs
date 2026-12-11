using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SIMS.Application.Interfaces.Services;
using System.Security.Claims;

namespace SIMS.API.Controllers;

[ApiController]
[Route("api/v1/quotes/{quoteId:guid}/proposal")]
[Authorize(Policy = AppPermissions.PoliciesView)]
public class ProposalGenerationController : ControllerBase
{
    private readonly IProposalGenerationService _service;

    public ProposalGenerationController(IProposalGenerationService service) => _service = service;
    private Guid CurrentUserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    // The "inland-marine/…" routes are kept so older links keep working; every line of
    // business now uses the same template-driven proposal.

    [HttpGet("html")]
    [HttpGet("inland-marine/html")]
    public async Task<IActionResult> GetHtml(Guid quoteId)
    {
        var result = await _service.GenerateHtmlAsync(quoteId);
        return result.IsSuccess
            ? Content(result.Value!, "text/html; charset=utf-8")
            : BadRequest(new { result.ErrorCode, result.ErrorMessage });
    }

    [HttpPost("html")]
    [HttpPost("inland-marine/html")]
    public async Task<IActionResult> SaveHtml(Guid quoteId)
    {
        var result = await _service.SaveHtmlAsync(quoteId, CurrentUserId);
        return result.IsSuccess
            ? Ok(result.Value)
            : BadRequest(new { result.ErrorCode, result.ErrorMessage });
    }

    [HttpPost("pdf")]
    [HttpPost("inland-marine/pdf")]
    public async Task<IActionResult> SavePdf(Guid quoteId)
    {
        var result = await _service.SavePdfAsync(quoteId, CurrentUserId);
        return result.IsSuccess
            ? Ok(result.Value)
            : BadRequest(new { result.ErrorCode, result.ErrorMessage });
    }

    [HttpPost("send-draft")]
    [HttpPost("inland-marine/send-draft")]
    public async Task<IActionResult> CreateSendDraft(Guid quoteId)
    {
        var result = await _service.CreateSendDraftAsync(quoteId, CurrentUserId);
        return result.IsSuccess
            ? Ok(result.Value)
            : BadRequest(new { result.ErrorCode, result.ErrorMessage });
    }
}
