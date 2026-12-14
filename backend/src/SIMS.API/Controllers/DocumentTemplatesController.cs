using System.Security.Claims;
using SIMS.Application.DTOs.DocumentTemplates;
using SIMS.Application.Interfaces.Services;
using SIMS.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace SIMS.API.Controllers;

[ApiController]
[Route("api/v1/document-templates")]
// Reads stay open to any signed-in user (document generation, pickers).
// Writes change the templates behind issued documents, so they need document-library.manage.
[Authorize]
public class DocumentTemplatesController : ControllerBase
{
    private readonly IDocumentTemplateService _service;

    public DocumentTemplatesController(IDocumentTemplateService service) => _service = service;

    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] TemplateEntityType? entityType = null,
        [FromQuery] bool includeInactive = false,
        [FromQuery] DocumentTemplateKind? kind = null)
    {
        var result = await _service.GetAllAsync(entityType, includeInactive, kind);
        return Ok(result);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var result = await _service.GetByIdAsync(id);
        return result.IsSuccess ? Ok(result.Value) : NotFound(new { result.ErrorMessage });
    }

    [HttpPost]
    [Authorize(Policy = AppPermissions.DocumentLibraryManage)]
    public async Task<IActionResult> Create([FromBody] DocumentTemplateCreateDto dto)
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var result = await _service.CreateAsync(dto, userId);
        if (!result.IsSuccess) return BadRequest(new { result.ErrorCode, result.ErrorMessage });
        return CreatedAtAction(nameof(GetById), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = AppPermissions.DocumentLibraryManage)]
    public async Task<IActionResult> Update(Guid id, [FromBody] DocumentTemplateUpdateDto dto)
    {
        var result = await _service.UpdateAsync(id, dto);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { result.ErrorCode, result.ErrorMessage });
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = AppPermissions.DocumentLibraryManage)]
    public async Task<IActionResult> Delete(Guid id)
    {
        var result = await _service.DeleteAsync(id);
        return result.IsSuccess ? NoContent() : NotFound(new { result.ErrorMessage });
    }
}
