using SIMS.Application.Common;
using SIMS.Application.DTOs.Attachments;

namespace SIMS.Application.Interfaces.Services;

/// <summary>
/// Quote proposals for every line of business. The layout is always the Doc Library template
/// set up on the Proposal Documents configuration for the quote's program / carrier / line / state.
/// </summary>
public interface IProposalGenerationService
{
    Task<Result<string>> GenerateHtmlAsync(Guid quoteId);
    Task<Result<GeneratedDocumentDto>> SaveHtmlAsync(Guid quoteId, Guid userId);
    Task<Result<GeneratedDocumentDto>> SavePdfAsync(Guid quoteId, Guid userId);
    Task<Result<ProposalSendDraftDto>> CreateSendDraftAsync(Guid quoteId, Guid userId);
}

public sealed record ProposalSendDraftDto(
    GeneratedDocumentDto GeneratedDocument,
    Guid CommunicationId);
