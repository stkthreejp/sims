using SIMS.Application.Common;
using SIMS.Application.Interfaces.Services;

namespace SIMS.Application.Interfaces.Services;

public interface IPolicyAssemblyService
{
    Task<Result<GeneratedDocumentDto>> AssembleAndFileAsync(Guid policyId, Guid userId, bool isPreview = false, Guid? policyVersionId = null, Guid? policyTransactionId = null, DateOnly? issuedDate = null);
    Task<Result<GeneratedDocumentDto>> TestMergeTemplateAsync(Guid templateId, Guid policyId, Guid userId);
}
