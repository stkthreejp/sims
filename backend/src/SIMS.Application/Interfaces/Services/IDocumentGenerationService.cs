using SIMS.Application.Common;
using SIMS.Application.DTOs.Attachments;
using SIMS.Domain.Enums;

namespace SIMS.Application.Interfaces.Services;

public interface IDocumentGenerationService
{
    /// <summary>
    /// Fills a template with entity data, converts to PDF, stores in blob storage,
    /// saves the generated file as an attachment, and returns a signed download URL.
    /// </summary>
    Task<Result<GeneratedDocumentDto>> GenerateAsync(Guid templateId, TemplateEntityType entityType, Guid entityId, DocumentType? documentType, Guid userId);
    Task<Result<GeneratedDocumentDto>> GenerateForPolicyTransactionAsync(Guid templateId, Guid policyId, Guid policyTransactionId, DocumentType documentType, Guid userId);

    /// <summary>
    /// A second copy of a transaction document for another recipient (e.g. a loss payee's copy of a
    /// cancellation notice). <paramref name="overrideValues"/> replace merge values such as
    /// <c>Recipient.Name</c>; <paramref name="fileNameSuffix"/> tells the copies apart.
    /// </summary>
    Task<Result<GeneratedDocumentDto>> GenerateNoticeCopyAsync(
        Guid templateId,
        Guid policyId,
        Guid policyTransactionId,
        DocumentType documentType,
        Guid userId,
        IReadOnlyDictionary<string, object?> overrideValues,
        string fileNameSuffix)
        => GenerateForPolicyTransactionAsync(templateId, policyId, policyTransactionId, documentType, userId);
}

public sealed record GeneratedDocumentDto(string Url, AttachmentDto Attachment);
