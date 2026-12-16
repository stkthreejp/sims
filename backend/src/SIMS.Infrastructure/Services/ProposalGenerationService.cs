using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SIMS.Application.Common;
using SIMS.Application.DTOs.Accounting;
using SIMS.Application.DTOs.Attachments;
using SIMS.Application.DTOs.OutboundCommunications;
using SIMS.Application.DTOs.ProposalDocuments;
using SIMS.Application.Interfaces.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Entities.Rating;
using SIMS.Domain.Enums;
using SIMS.Infrastructure.Data;
using InvoiceLineEntity = SIMS.Domain.Entities.Accounting.InvoiceLine;

namespace SIMS.Infrastructure.Services;

/// <summary>
/// Generates quote proposals for any line of business. The layout always comes from the
/// Doc Library template picked on the Proposal Documents setup (program / carrier / line /
/// state), followed by any state notices set up there. Nothing about a proposal's design is
/// hard-wired here: switching a proposal means pointing the setup at another template.
/// </summary>
public class ProposalGenerationService : IProposalGenerationService
{
    private readonly ApplicationDbContext _db;
    private readonly IAttachmentService _attachments;
    private readonly IHtmlToPdfService _htmlToPdf;
    private readonly IOutboundCommunicationService _outboundCommunications;
    private readonly IProposalDocumentConfigurationService _proposalDocuments;
    private readonly IDocumentMergeService _merge;
    private readonly IFeeCalculationService? _feeCalculation;
    private readonly IClaimsHandlerService? _claimsHandlers;
    private readonly string? _mailboxAddress;

    public ProposalGenerationService(
        ApplicationDbContext db,
        IAttachmentService attachments,
        IHtmlToPdfService htmlToPdf,
        IOutboundCommunicationService outboundCommunications,
        IProposalDocumentConfigurationService proposalDocuments,
        IDocumentMergeService merge,
        IConfiguration config,
        IFeeCalculationService? feeCalculation = null,
        IClaimsHandlerService? claimsHandlers = null)
    {
        _db = db;
        _attachments = attachments;
        _htmlToPdf = htmlToPdf;
        _outboundCommunications = outboundCommunications;
        _proposalDocuments = proposalDocuments;
        _merge = merge;
        _feeCalculation = feeCalculation;
        _claimsHandlers = claimsHandlers;
        _mailboxAddress = config["GraphApi:MailboxAddress"];
    }

    public async Task<Result<string>> GenerateHtmlAsync(Guid quoteId)
    {
        var quote = await _db.Quotes
            .AsSplitQuery()
            .Include(q => q.Carrier)
            .Include(q => q.UWWriteup).ThenInclude(w => w!.Conditions)
            .Include(q => q.Submission).ThenInclude(s => s.Insured)
            .Include(q => q.Submission).ThenInclude(s => s.Agent)
            .Include(q => q.Submission).ThenInclude(s => s.Underwriter)
            .Include(q => q.Submission).ThenInclude(s => s.Locations)
            .Include(q => q.Submission).ThenInclude(s => s.Equipment).ThenInclude(e => e.EquipmentType)
            .Include(q => q.Submission).ThenInclude(s => s.Vehicles)
            .Include(q => q.Submission).ThenInclude(s => s.Drivers)
            .Include(q => q.Submission).ThenInclude(s => s.AdditionalInterests)
            .Include(q => q.Submission).ThenInclude(s => s.IMCoverages)
            .Include(q => q.Submission).ThenInclude(s => s.GLCoverages)
            .Include(q => q.Submission).ThenInclude(s => s.GLClassifications)
            .Include(q => q.Submission).ThenInclude(s => s.RenewingPolicy)
            .FirstOrDefaultAsync(q => q.Id == quoteId);

        if (quote == null)
            return Result<string>.Failure("NOT_FOUND", "Quote not found.");

        var forms = await _db.QuotePolicyFormSelections
            .AsNoTracking()
            .Include(f => f.PolicyFormTemplate)
            .Where(f => f.QuoteId == quoteId && f.IsIncluded && !f.IsDeleted)
            .OrderBy(f => f.SequenceOrder)
            .ToListAsync();
        if (forms.Count == 0)
            return Result<string>.Failure("POLICY_FORMS_REQUIRED", "Select the policy forms for this quote before generating or sending a proposal.");

        var selection = await _proposalDocuments.ResolveForQuoteAsync(quoteId);
        if (!selection.IsSuccess || selection.Value == null)
        {
            return selection.ErrorCode == "PROPOSAL_NOT_CONFIGURED"
                ? Result<string>.Failure("PROPOSAL_NOT_CONFIGURED",
                    $"No proposal template is set up for {ProposalMergeData.LineOfBusinessLabel(quote.LineOfBusiness)} with {quote.Carrier.Name}. "
                    + "Add one under Admin → Policy Forms → Proposal documents.")
                : Result<string>.Failure(selection.ErrorCode ?? "PROPOSAL_DOCUMENT_ERROR", selection.ErrorMessage ?? "Proposal document setup could not be resolved.");
        }

        var snapshot = await _db.QuoteRatingSnapshots
            .AsNoTracking()
            .Include(s => s.Lines)
            .Where(s => s.QuoteId == quoteId)
            .OrderByDescending(s => s.RatedAt)
            .FirstOrDefaultAsync();

        var feeLines = await CalculateFeesAsync(quote);
        var umr = await ResolveLondonUmrAsync(quote);
        var data = ProposalMergeData.Build(quote, snapshot, feeLines, forms, umr, DateOnly.FromDateTime(DateTime.Today));
        var claimsHandler = _claimsHandlers is null
            ? null
            : await _claimsHandlers.ResolveAsync(quote.ProgramId, quote.CarrierId, quote.LineOfBusiness, selection.Value!.State, quote.EffectiveDate);
        ProposalMergeData.AddClaimsHandler(data, claimsHandler);

        return await BuildHtmlAsync(selection.Value, data);
    }

    private async Task<Result<string>> BuildHtmlAsync(ProposalDocumentSelectionDto selection, DocumentMergeData data)
    {
        var templateIds = selection.Notices
            .Select(n => n.DocumentTemplateId)
            .Append(selection.Proposal.DocumentTemplateId)
            .Distinct()
            .ToList();
        var templates = await _db.DocumentTemplates
            .AsNoTracking()
            .Where(t => templateIds.Contains(t.Id) && t.IsActive && !t.IsDeleted)
            .ToDictionaryAsync(t => t.Id);

        if (!templates.TryGetValue(selection.Proposal.DocumentTemplateId, out var proposalTemplate))
            return Result<string>.Failure("PROPOSAL_TEMPLATE_NOT_FOUND", "The configured proposal template is missing or inactive.");

        // Values are HTML-encoded (an insured named "Smith & Sons" must not break the markup);
        // the template's own markup is left as written.
        var html = _merge.MergeText(proposalTemplate.HtmlContent, data);
        var notices = new List<string>();

        foreach (var notice in selection.Notices.OrderBy(n => n.SequenceOrder).ThenBy(n => n.DocumentTemplateName))
        {
            if (!templates.TryGetValue(notice.DocumentTemplateId, out var noticeTemplate))
                return Result<string>.Failure("STATE_NOTICE_TEMPLATE_NOT_FOUND", $"The configured state notice template '{notice.DocumentTemplateName}' is missing or inactive.");

            var noticeHtml = _merge.MergeText(noticeTemplate.HtmlContent, data);
            if (!string.IsNullOrWhiteSpace(noticeHtml))
                notices.Add($"""<section class="proposal-state-notice" style="page-break-before: always;">{noticeHtml}</section>""");
        }

        return Result<string>.Success(AppendHtmlSections(html, notices));
    }

    private async Task<IReadOnlyList<InvoiceLineEntity>> CalculateFeesAsync(Quote quote)
    {
        if (_feeCalculation == null)
            return [];

        var premium = quote.PremiumAmount;
        var ctx = new PolicyContext(
            EffectiveDate: quote.EffectiveDate,
            GrossPremium: premium,
            StateCode: quote.Submission.Insured?.State ?? string.Empty,
            IsEndorsement: false,
            IsFilingState: quote.IsFilingState,
            CarrierId: quote.CarrierId,
            CompanyId: quote.CompanyId,
            ProducerId: quote.ProducerId,
            LineOfBusiness: quote.LineOfBusiness.ToString(),
            City: null,
            LicenseType: null,
            LocationCount: Math.Max(quote.Submission.Locations.Count(l => !l.IsDeleted), 1),
            VehicleCount: Math.Max(quote.Submission.Vehicles.Count(v => !v.IsDeleted), 1),
            ProgramConfigurationId: quote.ProgramId);

        var result = await _feeCalculation.CalculateAsync(ctx);
        return result.Lines
            .Where(l => l.Amount != 0m)
            .Select(l => new InvoiceLineEntity
            {
                FeeCode = l.FeeCode,
                FeeDisplayName = l.FeeDisplayName,
                FeeCategory = l.FeeCategory,
                Amount = l.Amount,
                IsTaxable = l.IsTaxable,
            })
            .ToList();
    }

    private async Task<string?> ResolveLondonUmrAsync(Quote quote)
    {
        if (quote.ProgramId is not Guid programId)
            return null;

        return await _db.ProgramCarrierLinesOfBusiness
            .AsNoTracking()
            .Where(l => l.IsActive
                && l.LineOfBusiness == quote.LineOfBusiness
                && l.ProgramCarrier.ProgramConfigurationId == programId
                && l.ProgramCarrier.CarrierId == quote.CarrierId)
            .Select(l => l.LondonUmr)
            .FirstOrDefaultAsync();
    }

    private static string AppendHtmlSections(string html, IReadOnlyList<string> sections)
    {
        if (sections.Count == 0)
            return html;

        var appended = string.Join(Environment.NewLine, sections);
        var bodyClose = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return bodyClose >= 0
            ? html.Insert(bodyClose, Environment.NewLine + appended + Environment.NewLine)
            : html + Environment.NewLine + appended;
    }

    public async Task<Result<GeneratedDocumentDto>> SaveHtmlAsync(Guid quoteId, Guid userId)
    {
        var htmlResult = await GenerateHtmlAsync(quoteId);
        if (!htmlResult.IsSuccess || string.IsNullOrWhiteSpace(htmlResult.Value))
            return Result<GeneratedDocumentDto>.Failure(htmlResult.ErrorCode ?? "PROPOSAL_ERROR", htmlResult.ErrorMessage ?? "Proposal could not be generated.");

        var bytes = Encoding.UTF8.GetBytes(htmlResult.Value);
        return await StoreAsync(quoteId, userId, bytes, "html", "text/html");
    }

    public async Task<Result<GeneratedDocumentDto>> SavePdfAsync(Guid quoteId, Guid userId)
    {
        var htmlResult = await GenerateHtmlAsync(quoteId);
        if (!htmlResult.IsSuccess || string.IsNullOrWhiteSpace(htmlResult.Value))
            return Result<GeneratedDocumentDto>.Failure(htmlResult.ErrorCode ?? "PROPOSAL_ERROR", htmlResult.ErrorMessage ?? "Proposal could not be generated.");

        byte[] pdfBytes;
        try
        {
            pdfBytes = await _htmlToPdf.ConvertAsync(htmlResult.Value);
        }
        catch (Exception ex)
        {
            return Result<GeneratedDocumentDto>.Failure("PDF_RENDER_FAILED", $"Proposal PDF could not be rendered: {ex.Message}");
        }

        return await StoreAsync(quoteId, userId, pdfBytes, "pdf", "application/pdf");
    }

    private async Task<Result<GeneratedDocumentDto>> StoreAsync(Guid quoteId, Guid userId, byte[] bytes, string extension, string contentType)
    {
        var quote = await _db.Quotes
            .AsNoTracking()
            .Where(q => q.Id == quoteId)
            .Select(q => new { q.QuoteNumber, q.LineOfBusiness })
            .FirstOrDefaultAsync();
        if (quote == null)
            return Result<GeneratedDocumentDto>.Failure("NOT_FOUND", "Quote not found.");

        var lobLabel = ProposalMergeData.LineOfBusinessLabel(quote.LineOfBusiness);
        var fileName = $"{SanitizeFileName(quote.QuoteNumber)}_{SanitizeFileName(lobLabel)}_Proposal_{DateTime.UtcNow:yyyyMMdd_HHmmss}.{extension}";

        await using var stream = new MemoryStream(bytes);
        var attachmentResult = await _attachments.CreateGeneratedAsync(
            DocumentEntityType.Policy,
            quoteId,
            stream,
            fileName,
            contentType,
            bytes.LongLength,
            DocumentType.ProposalQuoteLetter,
            $"Generated {lobLabel} proposal{(extension == "pdf" ? " PDF" : string.Empty)} for quote {quote.QuoteNumber} on {DateTime.UtcNow:MM/dd/yyyy HH:mm} UTC.",
            userId);

        if (!attachmentResult.IsSuccess || attachmentResult.Value == null)
            return Result<GeneratedDocumentDto>.Failure(attachmentResult.ErrorCode ?? "ATTACHMENT_SAVE_FAILED", attachmentResult.ErrorMessage ?? "Generated proposal could not be stored.");

        var urlResult = await _attachments.GetDownloadUrlAsync(attachmentResult.Value.Id, userId);
        if (!urlResult.IsSuccess || string.IsNullOrWhiteSpace(urlResult.Value))
            return Result<GeneratedDocumentDto>.Failure(urlResult.ErrorCode ?? "DOWNLOAD_URL_FAILED", urlResult.ErrorMessage ?? "Generated proposal was stored, but a download URL could not be created.");

        return Result<GeneratedDocumentDto>.Success(new GeneratedDocumentDto(urlResult.Value, attachmentResult.Value));
    }

    public async Task<Result<ProposalSendDraftDto>> CreateSendDraftAsync(Guid quoteId, Guid userId)
    {
        var generatedResult = await SavePdfAsync(quoteId, userId);
        if (!generatedResult.IsSuccess || generatedResult.Value == null)
            return Result<ProposalSendDraftDto>.Failure(generatedResult.ErrorCode ?? "PROPOSAL_ERROR", generatedResult.ErrorMessage ?? "Proposal could not be generated.");

        var quote = await _db.Quotes
            .Include(q => q.Submission).ThenInclude(s => s.Insured)
            .Include(q => q.Submission).ThenInclude(s => s.Agent)
            .Include(q => q.Submission).ThenInclude(s => s.Underwriter)
            .Include(q => q.Carrier)
            .FirstOrDefaultAsync(q => q.Id == quoteId);
        if (quote == null)
            return Result<ProposalSendDraftDto>.Failure("NOT_FOUND", "Quote not found.");

        var recipientEmail = quote.Submission.Agent?.Email ?? quote.Submission.Insured.Email;
        if (string.IsNullOrWhiteSpace(recipientEmail))
            return Result<ProposalSendDraftDto>.Failure("MISSING_RECIPIENT", "No agent or insured email address is available for this proposal.");

        var fromAddress = IsLocalPlaceholderEmail(quote.Submission.Underwriter.Email)
            ? _mailboxAddress
            : quote.Submission.Underwriter.Email;
        if (string.IsNullOrWhiteSpace(fromAddress))
            return Result<ProposalSendDraftDto>.Failure("MISSING_SENDER", "The underwriter does not have an email address.");

        var lobLabel = ProposalMergeData.LineOfBusinessLabel(quote.LineOfBusiness);
        var draftResult = await _outboundCommunications.CreateDraftAsync(new OutboundCommunicationCreateDto
        {
            EntityType = OutboundCommunicationEntityType.Quote,
            EntityId = quoteId,
            ToAddress = recipientEmail.Trim(),
            ToName = !string.IsNullOrWhiteSpace(quote.Submission.Agent?.Email)
                ? quote.Submission.Agent!.Name
                : quote.Submission.Insured.DisplayName,
            FromAddress = fromAddress.Trim(),
            FromName = quote.Submission.Underwriter.FullName,
            SenderType = OutboundCommunicationSenderType.CurrentUser,
            Subject = $"{lobLabel} Proposal - {{{{Insured.DisplayName}}}}",
            BodyHtml = BuildProposalEmailBody(lobLabel),
            AttachmentIds = [generatedResult.Value.Attachment.Id],
        }, userId);

        if (!draftResult.IsSuccess || draftResult.Value == null)
            return Result<ProposalSendDraftDto>.Failure(draftResult.ErrorCode ?? "EMAIL_DRAFT_FAILED", draftResult.ErrorMessage ?? "Proposal email draft could not be created.");

        return Result<ProposalSendDraftDto>.Success(new ProposalSendDraftDto(generatedResult.Value, draftResult.Value.Id));
    }

    private static string SanitizeFileName(string name) => Regex.Replace(name, @"[^\w\-]", "_").Trim('_');

    private static string BuildProposalEmailBody(string lobLabel)
    {
        return """
            <p>Please find attached our {{lobLabel}} proposal for {{Insured.DisplayName}}.</p>
            <p><strong>Carrier:</strong> {{Carrier.Name}}<br/>
            <strong>Effective:</strong> {{Quote.EffectiveDate | MM/dd/yyyy}}<br/>
            <strong>Expiration:</strong> {{Quote.ExpirationDate | MM/dd/yyyy}}<br/>
            <strong>Total Premium:</strong> {{Quote.TotalPremium | currency}}</p>
            <p>Please review and let us know if you would like to bind coverage.</p>
            <p>Thank you,<br/>{{UnderwriterName}}</p>
            """.Replace("{{lobLabel}}", lobLabel);
    }

    private static bool IsLocalPlaceholderEmail(string? email)
        => string.IsNullOrWhiteSpace(email) || email.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
}
