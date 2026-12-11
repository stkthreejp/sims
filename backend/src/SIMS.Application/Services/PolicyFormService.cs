using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using SIMS.Application.Common;
using SIMS.Application.DTOs.PolicyForms;
using SIMS.Application.Interfaces.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Enums;

namespace SIMS.Application.Services;

public class PolicyFormService : IPolicyFormService
{
    private readonly IServiceProvider _sp;
    private readonly IBlobStorageService _blob;
    private readonly IFileScanService _fileScan;
    private readonly long _maxFileSize;
    private readonly HashSet<string> _allowedExtensions;
    private readonly Dictionary<string, string> _contentTypesByExtension;

    public PolicyFormService(IServiceProvider sp, IBlobStorageService blob, IFileScanService fileScan, IConfiguration config)
    {
        _sp = sp;
        _blob = blob;
        _fileScan = fileScan;
        _maxFileSize = long.TryParse(config["Storage:MaxFileSizeBytes"], out var parsed) ? parsed : 52_428_800L;
        _allowedExtensions = [".pdf", ".doc", ".docx", ".html", ".htm"];
        _contentTypesByExtension = new(StringComparer.OrdinalIgnoreCase)
        {
            [".pdf"] = "application/pdf",
            [".doc"] = "application/msword",
            [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            [".html"] = "text/html",
            [".htm"] = "text/html",
        };
    }

    private DbContext Db => (DbContext)_sp.GetService(typeof(DbContext))!;

    public async Task<IReadOnlyList<PolicyFormTemplateDto>> GetTemplatesAsync(bool includeInactive = false)
    {
        var q = Db.Set<PolicyFormTemplate>()
            .Include(f => f.FieldMappings)
            .Include(f => f.DocumentTemplate)
            .AsQueryable();

        if (!includeInactive)
            q = q.Where(f => f.IsActive);

        var forms = await q
            .OrderBy(f => f.FormNumber)
            .ThenBy(f => f.EditionDate)
            .ToListAsync();

        var usage = await LoadFormUsageAsync();
        return forms.Select(f =>
        {
            var dto = MapTemplate(f);
            dto.UsedIn = usage.TryGetValue(f.Id, out var rows) ? rows : [];
            return dto;
        }).ToList();
    }

    // Which active packages each form sits in, so admins can see and filter forms by program
    // without putting program names in form or template names.
    private async Task<Dictionary<Guid, List<PolicyFormUsageDto>>> LoadFormUsageAsync()
    {
        var rows = await Db.Set<PolicyPackageForm>()
            .Where(pf => pf.PolicyPackageConfiguration.IsActive)
            .Select(pf => new
            {
                pf.PolicyFormTemplateId,
                PackageId = pf.PolicyPackageConfigurationId,
                ProgramName = pf.PolicyPackageConfiguration.ProgramConfiguration != null
                    ? pf.PolicyPackageConfiguration.ProgramConfiguration.Name
                    : null,
                CarrierName = pf.PolicyPackageConfiguration.Carrier.Name,
                pf.PolicyPackageConfiguration.LineOfBusiness,
                pf.PolicyPackageConfiguration.State,
            })
            .ToListAsync();

        return rows
            .GroupBy(r => r.PolicyFormTemplateId)
            .ToDictionary(
                g => g.Key,
                g => g
                    .GroupBy(r => r.PackageId)
                    .Select(p => p.First())
                    .Select(r => new PolicyFormUsageDto
                    {
                        PackageId = r.PackageId,
                        ProgramName = r.ProgramName,
                        Label = string.Join(" - ", new[]
                        {
                            r.ProgramName ?? r.CarrierName,
                            r.LineOfBusiness == PolicyLineOfBusiness.GeneralLiability ? "GL"
                                : r.LineOfBusiness == PolicyLineOfBusiness.InlandMarine ? "IM"
                                : r.LineOfBusiness.ToString(),
                            string.IsNullOrWhiteSpace(r.State) ? "All states" : r.State,
                        }),
                    })
                    .OrderBy(u => u.Label, StringComparer.OrdinalIgnoreCase)
                    .ToList());
    }

    public async Task<Result<PolicyFormTemplateDto>> GetTemplateAsync(Guid id)
    {
        var form = await Db.Set<PolicyFormTemplate>()
            .Include(f => f.FieldMappings)
            .Include(f => f.DocumentTemplate)
            .FirstOrDefaultAsync(f => f.Id == id);

        return form == null
            ? Result<PolicyFormTemplateDto>.Failure("NOT_FOUND", "Policy form template not found.")
            : Result<PolicyFormTemplateDto>.Success(MapTemplate(form));
    }

    public async Task<Result<PolicyFormTemplateDto>> CreateTemplateAsync(PolicyFormTemplateUpsertDto dto)
    {
        var validation = ValidateTemplate(dto);
        if (validation != null) return Result<PolicyFormTemplateDto>.Failure("VALIDATION", validation);

        var form = new PolicyFormTemplate();
        ApplyTemplate(form, dto);
        Db.Set<PolicyFormTemplate>().Add(form);
        await Db.SaveChangesAsync();
        return await GetTemplateAsync(form.Id);
    }

    public async Task<Result<PolicyFormTemplateDto>> UpdateTemplateAsync(Guid id, PolicyFormTemplateUpsertDto dto)
    {
        var validation = ValidateTemplate(dto);
        if (validation != null) return Result<PolicyFormTemplateDto>.Failure("VALIDATION", validation);

        var form = await Db.Set<PolicyFormTemplate>().FindAsync(id);
        if (form == null)
            return Result<PolicyFormTemplateDto>.Failure("NOT_FOUND", "Policy form template not found.");

        ApplyTemplate(form, dto);
        await Db.SaveChangesAsync();
        return await GetTemplateAsync(form.Id);
    }

    public async Task<Result<PolicyFormTemplateDto>> UploadTemplateFileAsync(Guid id, IFormFile file)
    {
        var form = await Db.Set<PolicyFormTemplate>().FindAsync(id);
        if (form == null)
            return Result<PolicyFormTemplateDto>.Failure("NOT_FOUND", "Policy form template not found.");

        if (file.Length == 0)
            return Result<PolicyFormTemplateDto>.Failure("EMPTY_FILE", "File is empty.");

        if (file.Length > _maxFileSize)
            return Result<PolicyFormTemplateDto>.Failure("FILE_TOO_LARGE", $"File exceeds the {_maxFileSize / 1024 / 1024}MB limit.");

        var safeFileName = System.Text.RegularExpressions.Regex.Replace(
            Path.GetFileName(file.FileName), @"[^\w.\-() ]", "_");
        if (string.IsNullOrWhiteSpace(safeFileName))
            return Result<PolicyFormTemplateDto>.Failure("UNSUPPORTED_FILE_TYPE", "File name is required.");

        var extension = Path.GetExtension(safeFileName).ToLowerInvariant();
        if (!_allowedExtensions.Contains(extension) || !_contentTypesByExtension.TryGetValue(extension, out var contentType))
            return Result<PolicyFormTemplateDto>.Failure("UNSUPPORTED_FILE_TYPE", "Only PDF, DOC, DOCX, and HTML policy forms are allowed.");

        var scan = await _fileScan.ScanAsync(file);
        if (!scan.IsAllowed)
            return Result<PolicyFormTemplateDto>.Failure(scan.ErrorCode ?? "FILE_SCAN_FAILED", scan.ErrorMessage ?? "The uploaded file could not be scanned.");

        if (!string.IsNullOrWhiteSpace(form.StoragePath))
            await _blob.DeleteAsync(form.StoragePath);

        string blobPath;
        using (var stream = file.OpenReadStream())
            blobPath = await _blob.UploadAsync(stream, safeFileName, contentType);

        form.FileName = safeFileName;
        form.ContentType = contentType;
        form.StoragePath = blobPath;
        form.IsFillable = string.Equals(extension, ".pdf", StringComparison.OrdinalIgnoreCase) && form.IsFillable;

        await Db.SaveChangesAsync();
        return await GetTemplateAsync(form.Id);
    }

    public async Task<Result<string>> GetTemplateDownloadUrlAsync(Guid id)
    {
        var form = await Db.Set<PolicyFormTemplate>().AsNoTracking().FirstOrDefaultAsync(f => f.Id == id);
        if (form == null)
            return Result<string>.Failure("NOT_FOUND", "Policy form template not found.");
        if (string.IsNullOrWhiteSpace(form.StoragePath) || string.IsNullOrWhiteSpace(form.FileName))
            return Result<string>.Failure("NO_FILE", "This policy form does not have an uploaded file.");

        return Result<string>.Success(await _blob.GetDownloadUrlAsync(form.StoragePath, form.FileName));
    }

    public async Task<Result> DeleteTemplateAsync(Guid id)
    {
        var form = await Db.Set<PolicyFormTemplate>().FindAsync(id);
        if (form == null) return Result.Failure("NOT_FOUND", "Policy form template not found.");

        var inUse = await Db.Set<PolicyPackageForm>().AnyAsync(p => p.PolicyFormTemplateId == id);
        if (inUse) return Result.Failure("IN_USE", "This form is used in one or more policy packages.");

        if (!string.IsNullOrWhiteSpace(form.StoragePath))
            await _blob.DeleteAsync(form.StoragePath);

        form.IsDeleted = true;
        form.DeletedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<PolicyFormFieldMappingDto>>> ReplaceMappingsAsync(Guid templateId, IReadOnlyList<PolicyFormFieldMappingUpsertDto> mappings)
    {
        var form = await Db.Set<PolicyFormTemplate>()
            .Include(f => f.FieldMappings)
            .FirstOrDefaultAsync(f => f.Id == templateId);
        if (form == null)
            return Result<IReadOnlyList<PolicyFormFieldMappingDto>>.Failure("NOT_FOUND", "Policy form template not found.");

        if (mappings.Any(m => string.IsNullOrWhiteSpace(m.PdfFieldName) || string.IsNullOrWhiteSpace(m.DataPath)))
            return Result<IReadOnlyList<PolicyFormFieldMappingDto>>.Failure("VALIDATION", "PDF field and data path are required for each mapping.");

        Db.Set<PolicyFormFieldMapping>().RemoveRange(form.FieldMappings);
        foreach (var mapping in mappings)
        {
            form.FieldMappings.Add(new PolicyFormFieldMapping
            {
                PolicyFormTemplateId = templateId,
                PdfFieldName = mapping.PdfFieldName.Trim(),
                DataPath = mapping.DataPath.Trim(),
                Format = mapping.Format?.Trim(),
            });
        }

        await Db.SaveChangesAsync();
        return Result<IReadOnlyList<PolicyFormFieldMappingDto>>.Success(form.FieldMappings.Select(MapMapping).ToList());
    }

    public Task<IReadOnlyList<DocumentTagDto>> GetDocumentTagsAsync()
        => Task.FromResult<IReadOnlyList<DocumentTagDto>>(DocumentTags);

    public async Task<IReadOnlyList<PolicyPackageConfigurationDto>> GetPackagesAsync(Guid? programConfigurationId = null, Guid? carrierId = null, PolicyLineOfBusiness? lineOfBusiness = null, string? state = null, bool includeInactive = false)
    {
        var q = Db.Set<PolicyPackageConfiguration>()
            .Include(p => p.ProgramConfiguration)
            .Include(p => p.Carrier)
            .Include(p => p.Forms).ThenInclude(f => f.PolicyFormTemplate)
            .AsQueryable();

        if (programConfigurationId.HasValue) q = q.Where(p => p.ProgramConfigurationId == programConfigurationId.Value);
        if (carrierId.HasValue) q = q.Where(p => p.CarrierId == carrierId.Value);
        if (lineOfBusiness.HasValue) q = q.Where(p => p.LineOfBusiness == lineOfBusiness.Value);
        if (!string.IsNullOrWhiteSpace(state)) q = q.Where(p => p.State == state.Trim().ToUpper());
        if (!includeInactive) q = q.Where(p => p.IsActive);

        var packages = await q
            .OrderBy(p => p.ProgramConfiguration == null ? string.Empty : p.ProgramConfiguration.Name)
            .ThenBy(p => p.Carrier.Name)
            .ThenBy(p => p.LineOfBusiness)
            .ThenBy(p => p.State)
            .ToListAsync();

        return packages.Select(MapPackage).ToList();
    }

    public async Task<Result<PolicyPackageConfigurationDto>> GetPackageAsync(Guid id)
    {
        var package = await Db.Set<PolicyPackageConfiguration>()
            .Include(p => p.ProgramConfiguration)
            .Include(p => p.Carrier)
            .Include(p => p.Forms).ThenInclude(f => f.PolicyFormTemplate)
            .FirstOrDefaultAsync(p => p.Id == id);

        return package == null
            ? Result<PolicyPackageConfigurationDto>.Failure("NOT_FOUND", "Policy package configuration not found.")
            : Result<PolicyPackageConfigurationDto>.Success(MapPackage(package));
    }

    public async Task<Result<PolicyPackageConfigurationDto>> CreatePackageAsync(PolicyPackageConfigurationUpsertDto dto)
    {
        var validation = await ValidatePackageAsync(dto);
        if (validation != null) return Result<PolicyPackageConfigurationDto>.Failure("VALIDATION", validation);

        var scope = await ResolveProgramScopeAsync(dto);
        if (!scope.IsSuccess) return Result<PolicyPackageConfigurationDto>.Failure("VALIDATION", scope.ErrorMessage!);

        var package = new PolicyPackageConfiguration();
        ApplyPackage(package, dto, scope.Value!);
        Db.Set<PolicyPackageConfiguration>().Add(package);
        await Db.SaveChangesAsync();
        return await GetPackageAsync(package.Id);
    }

    public async Task<Result<PolicyPackageConfigurationDto>> UpdatePackageAsync(Guid id, PolicyPackageConfigurationUpsertDto dto)
    {
        var validation = await ValidatePackageAsync(dto);
        if (validation != null) return Result<PolicyPackageConfigurationDto>.Failure("VALIDATION", validation);

        var package = await Db.Set<PolicyPackageConfiguration>().FindAsync(id);
        if (package == null)
            return Result<PolicyPackageConfigurationDto>.Failure("NOT_FOUND", "Policy package configuration not found.");

        var scope = await ResolveProgramScopeAsync(dto);
        if (!scope.IsSuccess) return Result<PolicyPackageConfigurationDto>.Failure("VALIDATION", scope.ErrorMessage!);

        ApplyPackage(package, dto, scope.Value!);
        await Db.SaveChangesAsync();
        return await GetPackageAsync(package.Id);
    }

    public async Task<Result> DeletePackageAsync(Guid id)
    {
        var package = await Db.Set<PolicyPackageConfiguration>().FindAsync(id);
        if (package == null) return Result.Failure("NOT_FOUND", "Policy package configuration not found.");

        package.IsDeleted = true;
        package.DeletedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return Result.Success();
    }

    public async Task<Result<PolicyPackageConfigurationDto>> ReplacePackageFormsAsync(Guid packageId, IReadOnlyList<PolicyPackageFormUpsertDto> forms)
    {
        var packageExists = await Db.Set<PolicyPackageConfiguration>().AnyAsync(p => p.Id == packageId);
        if (!packageExists)
            return Result<PolicyPackageConfigurationDto>.Failure("NOT_FOUND", "Policy package configuration not found.");

        if (forms.Any(f => f.PolicyFormTemplateId == Guid.Empty || f.SequenceOrder <= 0))
            return Result<PolicyPackageConfigurationDto>.Failure("VALIDATION", "Each package form needs a template and sequence.");

        var templateIds = forms.Select(f => f.PolicyFormTemplateId).Distinct().ToList();
        var existingTemplateCount = await Db.Set<PolicyFormTemplate>().CountAsync(f => templateIds.Contains(f.Id));
        if (existingTemplateCount != templateIds.Count)
            return Result<PolicyPackageConfigurationDto>.Failure("VALIDATION", "One or more selected forms were not found.");

        foreach (var form in forms.Where(f => f.FormType == PolicyFormType.Conditional && !string.IsNullOrWhiteSpace(f.TriggerConditionJson)))
        {
            if (!TryNormalizeJson(form.TriggerConditionJson, out _))
                return Result<PolicyPackageConfigurationDto>.Failure("VALIDATION", "Conditional form rules must be valid trigger rules.");
        }

        await using var transaction = await Db.Database.BeginTransactionAsync();
        await Db.Set<PolicyPackageForm>()
            .Where(f => f.PolicyPackageConfigurationId == packageId)
            .ExecuteDeleteAsync();

        var packageForms = forms.OrderBy(f => f.SequenceOrder).Select(form =>
        {
            var triggerConditionJson = form.FormType == PolicyFormType.Conditional && TryNormalizeJson(form.TriggerConditionJson, out var normalized)
                ? normalized
                : null;

            return new PolicyPackageForm
            {
                PolicyPackageConfigurationId = packageId,
                PolicyFormTemplateId = form.PolicyFormTemplateId,
                SequenceOrder = form.SequenceOrder,
                FormType = form.FormType,
                TriggerConditionJson = triggerConditionJson,
                Notes = form.Notes?.Trim(),
            };
        }).ToList();

        Db.Set<PolicyPackageForm>().AddRange(packageForms);
        try
        {
            await Db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateException ex)
        {
            return Result<PolicyPackageConfigurationDto>.Failure("SAVE_FAILED", ex.InnerException?.Message ?? ex.Message);
        }

        return await GetPackageAsync(packageId);
    }

    private static bool TryNormalizeJson(string? json, out string? normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(json))
            return true;

        try
        {
            using var doc = JsonDocument.Parse(json);
            normalized = doc.RootElement.GetRawText();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? ValidateTemplate(PolicyFormTemplateUpsertDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.FormNumber)) return "Form number is required.";
        if (string.IsNullOrWhiteSpace(dto.Name)) return "Form name is required.";
        return null;
    }

    private async Task<string?> ValidatePackageAsync(PolicyPackageConfigurationUpsertDto dto)
    {
        if (dto.CarrierId == Guid.Empty) return "Carrier is required.";
        var state = NormalizeState(dto.State);
        if (!state.IsSuccess) return state.ErrorMessage;
        if (string.IsNullOrWhiteSpace(dto.Name)) return "Package name is required.";
        if (!await Db.Set<Carrier>().AnyAsync(c => c.Id == dto.CarrierId))
            return "Carrier not found.";
        if (dto.ProgramConfigurationId.HasValue && !await Db.Set<ProgramConfiguration>().AnyAsync(p =>
                p.Id == dto.ProgramConfigurationId.Value &&
                p.IsActive &&
                !p.IsDeleted))
            return "Program not found.";
        return null;
    }

    private async Task<Result<ResolvedPolicyPackageProgramScope>> ResolveProgramScopeAsync(PolicyPackageConfigurationUpsertDto dto)
    {
        var state = NormalizeState(dto.State);
        if (!state.IsSuccess)
            return Result<ResolvedPolicyPackageProgramScope>.Failure("VALIDATION", state.ErrorMessage!);

        if (!dto.ProgramConfigurationId.HasValue)
            return Result<ResolvedPolicyPackageProgramScope>.Success(new(null, null, state.Value));

        var programId = dto.ProgramConfigurationId.Value;
        var asOfDate = DateOnly.FromDateTime(DateTime.UtcNow);

        if (state.Value == null)
        {
            var programLobId = await Db.Set<ProgramCarrierLineOfBusiness>()
                .Where(l =>
                    l.LineOfBusiness == dto.LineOfBusiness &&
                    l.IsActive &&
                    !l.IsDeleted &&
                    l.EffectiveDate <= asOfDate &&
                    (l.ExpirationDate == null || l.ExpirationDate >= asOfDate) &&
                    l.ProgramCarrier.IsActive &&
                    !l.ProgramCarrier.IsDeleted &&
                    l.ProgramCarrier.EffectiveDate <= asOfDate &&
                    (l.ProgramCarrier.ExpirationDate == null || l.ProgramCarrier.ExpirationDate >= asOfDate) &&
                    l.ProgramCarrier.CarrierId == dto.CarrierId &&
                    l.ProgramCarrier.ProgramConfigurationId == programId)
                .Select(l => (Guid?)l.Id)
                .FirstOrDefaultAsync();

            return programLobId.HasValue
                ? Result<ResolvedPolicyPackageProgramScope>.Success(new(programLobId.Value, null, null))
                : Result<ResolvedPolicyPackageProgramScope>.Failure("VALIDATION", "Selected carrier and line of business are not active for this program.");
        }

        var programStateId = await Db.Set<ProgramCarrierLobState>()
            .Where(s =>
                s.StateCode == state.Value &&
                s.IsActive &&
                !s.IsDeleted &&
                s.EffectiveDate <= asOfDate &&
                (s.ExpirationDate == null || s.ExpirationDate >= asOfDate) &&
                s.ProgramCarrierLineOfBusiness.LineOfBusiness == dto.LineOfBusiness &&
                s.ProgramCarrierLineOfBusiness.IsActive &&
                !s.ProgramCarrierLineOfBusiness.IsDeleted &&
                s.ProgramCarrierLineOfBusiness.EffectiveDate <= asOfDate &&
                (s.ProgramCarrierLineOfBusiness.ExpirationDate == null || s.ProgramCarrierLineOfBusiness.ExpirationDate >= asOfDate) &&
                s.ProgramCarrierLineOfBusiness.ProgramCarrier.IsActive &&
                !s.ProgramCarrierLineOfBusiness.ProgramCarrier.IsDeleted &&
                s.ProgramCarrierLineOfBusiness.ProgramCarrier.EffectiveDate <= asOfDate &&
                (s.ProgramCarrierLineOfBusiness.ProgramCarrier.ExpirationDate == null || s.ProgramCarrierLineOfBusiness.ProgramCarrier.ExpirationDate >= asOfDate) &&
                s.ProgramCarrierLineOfBusiness.ProgramCarrier.CarrierId == dto.CarrierId &&
                s.ProgramCarrierLineOfBusiness.ProgramCarrier.ProgramConfigurationId == programId)
            .Select(s => (Guid?)s.Id)
            .FirstOrDefaultAsync();

        return programStateId.HasValue
            ? Result<ResolvedPolicyPackageProgramScope>.Success(new(null, programStateId.Value, state.Value))
            : Result<ResolvedPolicyPackageProgramScope>.Failure("VALIDATION", "Selected carrier, line of business, and state are not active for this program.");
    }

    private static Result<string?> NormalizeState(string? state)
    {
        if (string.IsNullOrWhiteSpace(state))
            return Result<string?>.Success(null);

        var stateCode = state.Trim().ToUpperInvariant();
        return stateCode.Length == 2
            ? Result<string?>.Success(stateCode)
            : Result<string?>.Failure("VALIDATION", "State must be a two-letter code.");
    }

    private static void ApplyTemplate(PolicyFormTemplate form, PolicyFormTemplateUpsertDto dto)
    {
        form.FormNumber = dto.FormNumber.Trim();
        form.Name = dto.Name.Trim();
        form.EditionDate = dto.EditionDate?.Trim();
        form.DocumentType = dto.DocumentType;
        form.FileName = dto.FileName?.Trim();
        form.ContentType = dto.ContentType?.Trim();
        form.StoragePath = dto.StoragePath?.Trim();
        form.IsFillable = dto.IsFillable;
        form.IsActive = dto.IsActive;
        form.Notes = dto.Notes?.Trim();
        form.DocumentTemplateId = dto.DocumentTemplateId;
    }

    private static void ApplyPackage(PolicyPackageConfiguration package, PolicyPackageConfigurationUpsertDto dto, ResolvedPolicyPackageProgramScope scope)
    {
        package.CarrierId = dto.CarrierId;
        package.ProgramConfigurationId = dto.ProgramConfigurationId;
        package.LineOfBusiness = dto.LineOfBusiness;
        package.State = scope.State;
        package.ProgramCarrierLineOfBusinessId = dto.ProgramConfigurationId.HasValue ? scope.ProgramCarrierLineOfBusinessId : null;
        package.ProgramCarrierLobStateId = dto.ProgramConfigurationId.HasValue ? scope.ProgramCarrierLobStateId : null;
        package.Name = dto.Name.Trim();
        package.IsActive = dto.IsActive;
    }

    private static PolicyFormTemplateDto MapTemplate(PolicyFormTemplate f) => new()
    {
        Id = f.Id,
        FormNumber = f.FormNumber,
        Name = f.Name,
        EditionDate = f.EditionDate,
        DocumentType = f.DocumentType,
        FileName = f.FileName,
        ContentType = f.ContentType,
        StoragePath = f.StoragePath,
        IsFillable = f.IsFillable,
        IsActive = f.IsActive,
        Notes = f.Notes,
        DocumentTemplateId = f.DocumentTemplateId,
        DocumentTemplateName = f.DocumentTemplate?.Name,
        FieldMappings = f.FieldMappings.OrderBy(m => m.PdfFieldName).Select(MapMapping).ToList(),
        UpdatedAt = f.UpdatedAt,
    };

    private static PolicyFormFieldMappingDto MapMapping(PolicyFormFieldMapping m) => new()
    {
        Id = m.Id,
        PdfFieldName = m.PdfFieldName,
        DataPath = m.DataPath,
        Format = m.Format,
    };

    private static readonly IReadOnlyList<DocumentTagDto> DocumentTags =
    [
        Tag("Insured.DisplayName", "Named insured", "Insured"),
        Tag("Insured.Name", "Named insured", "Insured"),
        Tag("Insured.CompanyName", "Company name", "Insured"),
        Tag("Insured.Dba", "DBA", "Insured"),
        Tag("Insured.FirstName", "First name", "Insured"),
        Tag("Insured.LastName", "Last name", "Insured"),
        Tag("Insured.AddressLine1", "Address line 1", "Insured"),
        Tag("Insured.AddressLine2", "Address line 2", "Insured"),
        Tag("Insured.City", "City", "Insured"),
        Tag("Insured.State", "State", "Insured"),
        Tag("Insured.ZipCode", "ZIP code", "Insured"),
        Tag("Insured.FullAddress", "Full address", "Insured"),
        Tag("Insured.Email", "Email", "Insured"),
        Tag("Insured.Phone", "Phone", "Insured"),

        Tag("Submission.SubmissionNumber", "Submission number", "Submission"),

        Tag("Quote.QuoteNumber", "Quote number", "Quote"),
        Tag("Quote.PolicyNumber", "Quoted policy number", "Quote"),
        Tag("Quote.EffectiveDate", "Effective date", "Quote", "Date", "MM/dd/yyyy"),
        Tag("Quote.ExpirationDate", "Expiration date", "Quote", "Date", "MM/dd/yyyy"),
        Tag("Quote.PremiumAmount", "Premium", "Quote", "Currency", "currency"),
        Tag("Quote.TaxesAndFees", "Taxes and fees", "Quote", "Currency", "currency"),
        Tag("Quote.TotalPremium", "Total premium", "Quote", "Currency", "currency"),
        Tag("Quote.CoverageDescription", "Coverage description", "Quote"),
        Tag("Quote.Deductible", "Deductible", "Quote", "Currency", "currency"),
        Tag("Quote.Limit", "Limit", "Quote", "Currency", "currency"),
        Tag("Quote.UninsuredMotoristLimit", "Uninsured motorist limit", "Quote", "Currency", "currency"),
        Tag("Quote.MedicalPaymentsLimit", "Medical payments limit", "Quote", "Currency", "currency"),
        Tag("Quote.LineOfBusiness", "Line of business", "Quote"),

        Tag("Policy.PolicyNumber", "Policy number", "Policy"),
        Tag("Policy.EffectiveDate", "Effective date", "Policy", "Date", "MM/dd/yyyy"),
        Tag("Policy.ExpirationDate", "Expiration date", "Policy", "Date", "MM/dd/yyyy"),
        Tag("Policy.BoundDate", "Bound date", "Policy", "Date", "MM/dd/yyyy"),
        Tag("Policy.IssuedDate", "Issued date", "Policy", "Date", "MM/dd/yyyy"),
        Tag("Policy.PremiumAmount", "Premium", "Policy", "Currency", "currency"),
        Tag("Policy.TaxesAndFees", "Taxes and fees", "Policy", "Currency", "currency"),
        Tag("Policy.TotalPremium", "Total premium", "Policy", "Currency", "currency"),
        Tag("Policy.LineOfBusiness", "Line of business", "Policy"),

        Tag("Carrier.Name", "Carrier name", "Carrier"),
        Tag("Carrier.Naic", "NAIC", "Carrier"),

        Tag("SurplusLines.StampingWording", "SL stamping wording", "Surplus Lines"),
        Tag("SurplusLines.RequiredNotice", "SL required notice", "Surplus Lines"),

        Tag("GL.EachOccurrence", "Each occurrence limit", "General Liability", "Currency", "currency"),
        Tag("GL.GeneralAggregate", "General aggregate limit", "General Liability", "Currency", "currency"),
        Tag("GL.ProductsCompletedOps", "Products/completed operations aggregate", "General Liability", "Currency", "currency"),
        Tag("GL.PersonalAndAdvInjury", "Personal and advertising injury limit", "General Liability", "Currency", "currency"),
        Tag("GL.DamageToRentedPremises", "Damage to premises rented to you", "General Liability", "Currency", "currency"),
        Tag("GL.MedicalExpense", "Medical expense limit", "General Liability", "Currency", "currency"),
        Tag("GL.LoggingLumberingLimit", "Logging and lumbering endorsement limit", "General Liability", "Currency", "currency"),
        Tag("GL.AdditionalInsuredBlanket", "Blanket additional insured (Yes/No)", "General Liability"),
        Tag("GL.AdditionalInsuredCount", "Additional insured count", "General Liability", "Number", "number"),
        Tag("GL.WaiverOfSubrogationBlanket", "Blanket waiver of subrogation (Yes/No)", "General Liability"),
        Tag("GL.WaiverOfSubrogationCount", "Waiver of subrogation count", "General Liability", "Number", "number"),
        Tag("GL.PrimaryNonContributory", "Primary and non-contributory (Yes/No)", "General Liability"),
        Tag("GL.Terrorism", "Terrorism (TRIA) purchased (Yes/No)", "General Liability"),
        Tag("GL.OptionalEndorsementPremium", "Total optional endorsement premium", "General Liability", "Currency", "currency"),
        Tag("Insured.FormOfBusiness", "Form of business", "Insured"),
        Tag("Submission.DescriptionOfOperations", "Description of operations", "Submission"),
        Tag("Policy.PreviousPolicyNumber", "Previous policy number", "Policy"),
        Tag("Policy.FeesTotal", "Total taxes, surcharges and fees", "Policy", "Currency", "currency"),
        Tag("Program.Umr", "London UMR", "Program"),

        Tag("ItemNumber", "Item number", "Equipment", "Number", "number", "Equipment"),
        Tag("Description", "Description", "Equipment", repeatBlock: "Equipment"),
        Tag("Year", "Year", "Equipment", "Number", "number", "Equipment"),
        Tag("Make", "Make", "Equipment", repeatBlock: "Equipment"),
        Tag("Model", "Model", "Equipment", repeatBlock: "Equipment"),
        Tag("SerialNumber", "Serial number", "Equipment", repeatBlock: "Equipment"),
        Tag("Value", "Value", "Equipment", "Currency", "currency", "Equipment"),
        Tag("Limit", "Limit", "Equipment", "Currency", "currency", "Equipment"),
        Tag("Deductible", "Deductible", "Equipment", "Currency", "currency", "Equipment"),
        Tag("Location", "Location", "Equipment", repeatBlock: "Equipment"),
        Tag("Territory", "Territory", "Equipment", repeatBlock: "Equipment"),

        Tag("Name", "Name", "Additional Interests", repeatBlock: "AdditionalInterests"),
        Tag("Address", "Address", "Additional Interests", repeatBlock: "AdditionalInterests"),
        Tag("Types", "Interest types", "Additional Interests", repeatBlock: "AdditionalInterests"),
        Tag("LoanNumber", "Loan or contract number", "Additional Interests", repeatBlock: "AdditionalInterests"),
        Tag("Name", "Named insured", "Named Insureds", repeatBlock: "NamedInsureds"),
        Tag("Address", "Address", "Named Insureds", repeatBlock: "NamedInsureds"),
        Tag("Name", "Additional insured", "Additional Insureds", repeatBlock: "AdditionalInsureds"),
        Tag("Address", "Address", "Additional Insureds", repeatBlock: "AdditionalInsureds"),
        Tag("Name", "Waiver of subrogation party", "Waivers of Subrogation", repeatBlock: "WaiversOfSubrogation"),
        Tag("Address", "Address", "Waivers of Subrogation", repeatBlock: "WaiversOfSubrogation"),

        Tag("UnitNumber", "Unit number", "Vehicles", "Number", "number", "Vehicles"),
        Tag("Year", "Year", "Vehicles", "Number", "number", "Vehicles"),
        Tag("Make", "Make", "Vehicles", repeatBlock: "Vehicles"),
        Tag("Model", "Model", "Vehicles", repeatBlock: "Vehicles"),
        Tag("Vin", "VIN", "Vehicles", repeatBlock: "Vehicles"),
        Tag("StatedValue", "Stated value", "Vehicles", "Currency", "currency", "Vehicles"),
        Tag("CompDeductible", "Comprehensive deductible", "Vehicles", "Currency", "currency", "Vehicles"),
        Tag("CollDeductible", "Collision deductible", "Vehicles", "Currency", "currency", "Vehicles"),

        Tag("LocationNumber", "Location number", "GL Classifications", "Number", "number", "GLClassifications"),
        Tag("ClassCode", "Class code", "GL Classifications", repeatBlock: "GLClassifications"),
        Tag("ClassDescription", "Classification", "GL Classifications", repeatBlock: "GLClassifications"),
        Tag("PremiumBasis", "Premium basis", "GL Classifications", repeatBlock: "GLClassifications"),
        Tag("Exposure", "Exposure", "GL Classifications", "Number", "number", "GLClassifications"),
        Tag("Premium", "Class premium", "GL Classifications", "Currency", "currency", "GLClassifications"),

        Tag("LocationNumber", "Location number", "Locations", "Number", "number", "Locations"),
        Tag("Address", "Street address", "Locations", repeatBlock: "Locations"),
        Tag("City", "City", "Locations", repeatBlock: "Locations"),
        Tag("State", "State", "Locations", repeatBlock: "Locations"),
        Tag("ZipCode", "ZIP code", "Locations", repeatBlock: "Locations"),
        Tag("County", "County", "Locations", repeatBlock: "Locations"),
        Tag("FullAddress", "Full address", "Locations", repeatBlock: "Locations"),

        Tag("EndorsementName", "Endorsement", "Optional Endorsements", repeatBlock: "OptionalEndorsements"),
        Tag("EndorsementPremium", "Endorsement premium", "Optional Endorsements", "Currency", "currency", "OptionalEndorsements"),

        Tag("FeeName", "Tax or fee", "Taxes and Fees", repeatBlock: "Fees"),
        Tag("FeeCategory", "Category", "Taxes and Fees", repeatBlock: "Fees"),
        Tag("FeeAmount", "Amount", "Taxes and Fees", "Currency", "currency", "Fees"),

        Tag("FormNumber", "Form number", "Forms", repeatBlock: "PolicyForms"),
        Tag("FormName", "Form name", "Forms", repeatBlock: "PolicyForms"),
        Tag("EditionDate", "Edition date", "Forms", repeatBlock: "PolicyForms"),
        Tag("Status", "Included or excluded", "Forms", repeatBlock: "PolicyForms"),
        Tag("RowNumber", "Row number in any repeat block (1, 2, 3)", "Repeat blocks", "Number"),
        Tag("RowNumber2", "Two-digit row number in any repeat block (01, 02)", "Repeat blocks"),

        // Quote proposals (Proposal Documents templates)
        Tag("Proposal.Number", "Proposal number (quote number)", "Proposal"),
        Tag("Proposal.Date", "Proposal date (today)", "Proposal", "Date", "MMMM d, yyyy"),
        Tag("Proposal.ValidUntil", "Quote valid until (today + 30 days)", "Proposal", "Date", "MMMM d, yyyy"),
        Tag("Proposal.Year", "Effective year", "Proposal"),
        Tag("Proposal.BasePremium", "Premium before optional endorsements", "Proposal", "Currency", "currency"),
        Tag("Proposal.EndorsementPremium", "Optional endorsement premium", "Proposal", "Currency", "currency"),
        Tag("Proposal.Premium", "Total premium (rated)", "Proposal", "Currency", "currency"),
        Tag("Proposal.FeesTotal", "Taxes and fees (calculated for the quote)", "Proposal", "Currency", "currency"),
        Tag("Proposal.TotalCost", "Premium plus taxes and fees", "Proposal", "Currency", "currency"),
        Tag("Insured.DbaLine", "\"dba …\" line (blank when no DBA)", "Insured"),
        Tag("Insured.CityStateZip", "City, state ZIP", "Insured"),
        Tag("Carrier.AmBestRating", "A.M. Best rating", "Carrier"),
        Tag("Agent.Name", "Agent name", "Agent"),
        Tag("Agent.Agency", "Agency", "Agent"),
        Tag("Agent.Email", "Agent email", "Agent"),
        Tag("Underwriter.Name", "Underwriter", "Underwriter"),
        Tag("Underwriter.Email", "Underwriter email", "Underwriter"),
        Tag("Claims.HandlerName", "Claims handler (TPA) name", "Claims Handler"),
        Tag("Claims.ContactName", "Claims handler contact person", "Claims Handler"),
        Tag("Claims.Phone", "Claims handler phone", "Claims Handler"),
        Tag("Claims.TollFreePhone", "Claims handler toll-free phone", "Claims Handler"),
        Tag("Claims.Fax", "Claims handler fax", "Claims Handler"),
        Tag("Claims.Email", "Claims handler email", "Claims Handler"),
        Tag("Claims.Website", "Claims handler website", "Claims Handler"),
        Tag("Claims.AddressLine1", "Claims handler address line 1", "Claims Handler"),
        Tag("Claims.AddressLine2", "Claims handler address line 2", "Claims Handler"),
        Tag("Claims.CityStateZip", "Claims handler city, state ZIP", "Claims Handler"),
        Tag("Claims.ReportingInstructions", "Claims reporting instructions", "Claims Handler"),
        Tag("Claims.PhoneDisplay", "Claims phone (falls back to 'Provided with policy')", "Claims Handler"),
        Tag("Claims.EmailDisplay", "Claims email (falls back to 'Provided with policy')", "Claims Handler"),
        Tag("Claims.AddressDisplay1", "Claims address line 1 (with fallback wording)", "Claims Handler"),
        Tag("Claims.AddressDisplay2", "Claims address line 2 (with fallback wording)", "Claims Handler"),
        Tag("Locations.Count", "Number of locations", "Locations", "Number", "number"),
        Tag("Locations.States", "States (NC · SC · GA)", "Locations"),
        Tag("PolicyForms.Count", "Number of forms selected", "Forms", "Number", "number"),
        Tag("GLClassifications.Count", "Number of GL classifications", "General Liability", "Number", "number"),
        Tag("GL.PremOpsTotal", "Premises/operations premium total", "General Liability", "Currency", "currency0"),
        Tag("GL.ProductsTotal", "Products/completed ops premium total", "General Liability", "Currency", "currency0"),
        Tag("GL.ClassPremiumTotal", "Classification premium total", "General Liability", "Currency", "currency0"),
        Tag("GL.ScheduleModifier", "Schedule rating factor", "General Liability", "Number", "0.00"),
        Tag("Location", "Location / premises", "GL Classifications", repeatBlock: "GLClassifications"),
        Tag("Rate", "Prem/ops rate", "GL Classifications", "Number", "0.000", "GLClassifications"),
        Tag("PremOpsPremium", "Prem/ops premium", "GL Classifications", "Currency", "currency0", "GLClassifications"),
        Tag("ProductsPremium", "Products/completed ops premium", "GL Classifications", "Currency", "currency0", "GLClassifications"),
        Tag("EndorsementDetail", "Limit or scope", "Optional Endorsements", repeatBlock: "OptionalEndorsements"),
        Tag("EndorsementStatus", "Included", "Optional Endorsements", repeatBlock: "OptionalEndorsements"),
        Tag("OptionalEndorsements.Count", "Number of optional endorsements", "Optional Endorsements", "Number", "number"),
        Tag("ConditionText", "Quote condition / subjectivity", "Quote Conditions", repeatBlock: "QuoteConditions"),
        Tag("IM.ScheduledEquipmentTotal", "Scheduled equipment total (TIV)", "Inland Marine", "Currency", "currency0"),
        Tag("IM.UnscheduledEquipmentLimit", "Unscheduled equipment limit", "Inland Marine", "Currency", "currency0"),
        Tag("IM.MaximumValueAnyOneItem", "Maximum any one item", "Inland Marine", "Currency", "currency0"),
        Tag("IM.Deductible", "Deductible", "Inland Marine", "Currency", "currency0"),
        Tag("IM.CoinsurancePercentage", "Coinsurance", "Inland Marine"),
        Tag("IM.EquipmentCount", "Number of scheduled items", "Inland Marine", "Number", "number"),
        Tag("IM.EquipmentPremiumTotal", "Equipment premium total", "Inland Marine", "Currency", "currency"),
        Tag("IM.DebrisRemoval", "Debris removal (Included/Excluded)", "Inland Marine"),
        Tag("IM.DebrisRemovalPremium", "Debris removal premium", "Inland Marine", "Currency", "currency"),
        Tag("IM.RentalReimbursement", "Rental reimbursement (Included/Excluded)", "Inland Marine"),
        Tag("IM.RentalReimbursementPremium", "Rental reimbursement premium", "Inland Marine", "Currency", "currency"),
        Tag("IM.TowingStorageRecovery", "Towing, storage & recovery (Included/Excluded)", "Inland Marine"),
        Tag("IM.TowingStorageRecoveryPremium", "Towing, storage & recovery premium", "Inland Marine", "Currency", "currency"),
        Tag("IM.NewlyAcquiredEquipment", "Newly acquired equipment (Included/Excluded)", "Inland Marine"),
        Tag("IM.NewlyAcquiredEquipmentPremium", "Newly acquired equipment premium", "Inland Marine", "Currency", "currency"),
        Tag("Vehicles.Count", "Number of scheduled vehicles", "Vehicles", "Number", "number"),
        Tag("Vehicles.PowerUnits", "Number of power units", "Vehicles", "Number", "number"),
        Tag("Vehicles.Trailers", "Number of trailers", "Vehicles", "Number", "number"),
        Tag("APD.TotalStatedValue", "Total stated value (TIV)", "Vehicles", "Currency", "currency0"),
        Tag("APD.MaxStatedValue", "Maximum any one unit", "Vehicles", "Currency", "currency0"),
        Tag("Auto.VehiclePremiumTotal", "Vehicle premium total", "Vehicles", "Currency", "currency"),
        Tag("Type", "Vehicle type", "Vehicles", repeatBlock: "Vehicles"),
        Tag("Premium", "Vehicle premium", "Vehicles", "Currency", "currency", "Vehicles"),
        Tag("DriverNumber", "Driver number", "Drivers", "Number", "number", "Drivers"),
        Tag("Name", "Driver name", "Drivers", repeatBlock: "Drivers"),
        Tag("LicenseState", "License state", "Drivers", repeatBlock: "Drivers"),
        Tag("DateHired", "Date hired", "Drivers", "Date", "MM/dd/yyyy", "Drivers"),
        Tag("Drivers.Count", "Number of drivers", "Drivers", "Number", "number"),
        Tag("Type", "Equipment type", "Equipment", repeatBlock: "Equipment"),
        Tag("SettlementBasis", "Valuation (ACV/RC)", "Equipment", repeatBlock: "Equipment"),
        Tag("Coinsurance", "Coinsurance", "Equipment", repeatBlock: "Equipment"),
        Tag("Premium", "Item premium", "Equipment", "Currency", "currency", "Equipment"),
        Tag("Items", "Scheduled items", "Loss Payees", repeatBlock: "LossPayees"),
        Tag("Name", "Loss payee", "Loss Payees", repeatBlock: "LossPayees"),
        Tag("FullAddress", "Address", "Loss Payees", repeatBlock: "LossPayees"),
    ];

    private static DocumentTagDto Tag(
        string tag,
        string label,
        string category,
        string dataType = "Text",
        string? defaultFormat = null,
        string? repeatBlock = null)
        => new()
        {
            Tag = tag,
            Label = label,
            Category = category,
            DataType = dataType,
            DefaultFormat = defaultFormat,
            IsRepeatable = repeatBlock != null,
            RepeatBlock = repeatBlock,
        };

    private static PolicyPackageConfigurationDto MapPackage(PolicyPackageConfiguration p) => new()
    {
        Id = p.Id,
        ProgramConfigurationId = p.ProgramConfigurationId,
        ProgramName = p.ProgramConfiguration?.Name,
        CarrierId = p.CarrierId,
        CarrierName = p.Carrier?.Name ?? string.Empty,
        LineOfBusiness = p.LineOfBusiness,
        State = p.State,
        ProgramCarrierLineOfBusinessId = p.ProgramCarrierLineOfBusinessId,
        ProgramCarrierLobStateId = p.ProgramCarrierLobStateId,
        Name = p.Name,
        IsActive = p.IsActive,
        Forms = p.Forms.OrderBy(f => f.SequenceOrder).Select(MapPackageForm).ToList(),
        UpdatedAt = p.UpdatedAt,
    };

    private static PolicyPackageFormDto MapPackageForm(PolicyPackageForm f) => new()
    {
        Id = f.Id,
        PolicyFormTemplateId = f.PolicyFormTemplateId,
        FormNumber = f.PolicyFormTemplate?.FormNumber ?? string.Empty,
        FormName = f.PolicyFormTemplate?.Name ?? string.Empty,
        EditionDate = f.PolicyFormTemplate?.EditionDate,
        SequenceOrder = f.SequenceOrder,
        FormType = f.FormType,
        TriggerConditionJson = f.TriggerConditionJson,
        Notes = f.Notes,
    };
}

internal sealed record ResolvedPolicyPackageProgramScope(
    Guid? ProgramCarrierLineOfBusinessId,
    Guid? ProgramCarrierLobStateId,
    string? State);
