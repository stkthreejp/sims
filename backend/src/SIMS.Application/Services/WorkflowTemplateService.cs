using SIMS.Application.Common;
using SIMS.Application.DTOs.Tasks;
using SIMS.Application.Interfaces.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace SIMS.Application.Services;

public class WorkflowTemplateService : IWorkflowTemplateService
{
    private readonly IServiceProvider _sp;
    private DbContext Db => (DbContext)_sp.GetService(typeof(DbContext))!;

    public WorkflowTemplateService(IServiceProvider sp) => _sp = sp;

    public async Task<IEnumerable<WorkflowTemplateListItemDto>> GetAllAsync()
    {
        var templates = await Db.Set<WorkflowTemplate>()
            .Include(t => t.TriggerEvent)
            .Include(t => t.Steps)
            .Include(t => t.EmailActions)
            .OrderBy(t => t.Name)
            .ToListAsync();

        return templates.Select(MapToListItem);
    }

    public async Task<Result<WorkflowTemplateDto>> GetByIdAsync(Guid id)
    {
        var template = await Db.Set<WorkflowTemplate>()
            .Include(t => t.TriggerEvent)
            .Include(t => t.Steps)
                .ThenInclude(s => s.TaskType)
            .Include(t => t.EmailActions)
                .ThenInclude(a => a.EmailTemplate)
            .FirstOrDefaultAsync(t => t.Id == id);

        return template == null
            ? Result<WorkflowTemplateDto>.Failure("NOT_FOUND", "Workflow template not found.")
            : Result<WorkflowTemplateDto>.Success(MapToDto(template));
    }

    public async Task<Result<WorkflowTemplateDto>> CreateAsync(WorkflowTemplateCreateDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            return Result<WorkflowTemplateDto>.Failure("VALIDATION", "Name is required.");

        var triggerEvent = await Db.Set<SystemEvent>().FirstOrDefaultAsync(e => e.Id == dto.TriggerEventId);
        if (triggerEvent == null)
            return Result<WorkflowTemplateDto>.Failure("NOT_FOUND", "Trigger event not found.");

        // The engine only matches templates whose entity type equals the record the event fires on.
        var firesOn = WorkflowEventCatalog.Find(triggerEvent.EventName)?.EntityType;
        if (firesOn.HasValue && firesOn.Value != dto.EntityType)
            return Result<WorkflowTemplateDto>.Failure("VALIDATION",
                $"'{triggerEvent.EventName}' fires on {firesOn.Value} records — set the entity type to {firesOn.Value}.");

        var template = new WorkflowTemplate
        {
            Name            = dto.Name.Trim(),
            Description     = dto.Description?.Trim(),
            IsActive        = dto.IsActive,
            TriggerEventId  = dto.TriggerEventId,
            EntityType      = dto.EntityType,
        };

        Db.Set<WorkflowTemplate>().Add(template);
        await Db.SaveChangesAsync();

        return await GetByIdAsync(template.Id);
    }

    public async Task<Result<WorkflowTemplateDto>> UpdateAsync(Guid id, WorkflowTemplateUpdateDto dto)
    {
        var template = await Db.Set<WorkflowTemplate>().FirstOrDefaultAsync(t => t.Id == id);
        if (template == null) return Result<WorkflowTemplateDto>.Failure("NOT_FOUND", "Workflow template not found.");

        if (string.IsNullOrWhiteSpace(dto.Name))
            return Result<WorkflowTemplateDto>.Failure("VALIDATION", "Name is required.");

        var triggerEvent = await Db.Set<SystemEvent>().FirstOrDefaultAsync(e => e.Id == dto.TriggerEventId);
        if (triggerEvent == null)
            return Result<WorkflowTemplateDto>.Failure("NOT_FOUND", "Trigger event not found.");

        // The engine only matches templates whose entity type equals the record the event fires on.
        var firesOn = WorkflowEventCatalog.Find(triggerEvent.EventName)?.EntityType;
        if (firesOn.HasValue && firesOn.Value != dto.EntityType)
            return Result<WorkflowTemplateDto>.Failure("VALIDATION",
                $"'{triggerEvent.EventName}' fires on {firesOn.Value} records — set the entity type to {firesOn.Value}.");

        template.Name           = dto.Name.Trim();
        template.Description    = dto.Description?.Trim();
        template.IsActive       = dto.IsActive;
        template.TriggerEventId = dto.TriggerEventId;
        template.EntityType     = dto.EntityType;
        template.UpdatedAt      = DateTime.UtcNow;

        await Db.SaveChangesAsync();
        return await GetByIdAsync(id);
    }

    public async Task<Result> DeleteAsync(Guid id)
    {
        var template = await Db.Set<WorkflowTemplate>().FirstOrDefaultAsync(t => t.Id == id);
        if (template == null) return Result.Failure("NOT_FOUND", "Workflow template not found.");

        var hasInstances = await Db.Set<TaskInstance>()
            .AnyAsync(ti => ti.WorkflowStep != null && ti.WorkflowStep.WorkflowTemplateId == id);
        if (hasInstances)
            return Result.Failure("HAS_INSTANCES", "Cannot delete a template that has generated task instances.");

        template.IsDeleted  = true;
        template.DeletedAt  = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return Result.Success();
    }

    public async Task<Result<WorkflowTemplateDto>> SetStepsAsync(Guid id, List<WorkflowStepUpsertDto> steps)
    {
        var template = await Db.Set<WorkflowTemplate>()
            .Include(t => t.Steps)
            .FirstOrDefaultAsync(t => t.Id == id);

        if (template == null) return Result<WorkflowTemplateDto>.Failure("NOT_FOUND", "Workflow template not found.");

        // Trigger conditions must be well-formed (the engine skips a step whose condition is malformed)
        foreach (var step in steps.Where(s => !string.IsNullOrWhiteSpace(s.TriggerCondition)))
        {
            WorkflowEngineService.EvaluateCondition(step.TriggerCondition, new Dictionary<string, object>(), out var conditionError);
            if (conditionError != null)
                return Result<WorkflowTemplateDto>.Failure("VALIDATION",
                    $"Step {step.StepOrder} condition: {conditionError}. Use Field=Value, Field!=Value, Field=A|B, joined with &&.");
        }

        // Validate all referenced task types exist
        var taskTypeIds = steps.Select(s => s.TaskTypeId).Distinct().ToList();
        var validTaskTypes = await Db.Set<TaskType>().Where(t => taskTypeIds.Contains(t.Id)).Select(t => t.Id).ToListAsync();
        if (validTaskTypes.Count != taskTypeIds.Count)
            return Result<WorkflowTemplateDto>.Failure("INVALID_TASK_TYPE", "One or more task type IDs are invalid.");

        // Remove old steps that are not in the new list (by Id)
        var incomingIds = steps.Where(s => s.Id.HasValue).Select(s => s.Id!.Value).ToHashSet();
        var toRemove = template.Steps.Where(s => !incomingIds.Contains(s.Id)).ToList();
        Db.Set<WorkflowStep>().RemoveRange(toRemove);

        var now = DateTime.UtcNow;

        foreach (var dto in steps)
        {
            if (dto.Id.HasValue)
            {
                var existing = template.Steps.FirstOrDefault(s => s.Id == dto.Id.Value);
                if (existing != null)
                {
                    existing.StepOrder        = dto.StepOrder;
                    existing.TaskTypeId       = dto.TaskTypeId;
                    existing.DependsOnStepId  = dto.DependsOnStepId;
                    existing.TriggerCondition = dto.TriggerCondition?.Trim();
                    existing.UpdatedAt        = now;
                }
            }
            else
            {
                Db.Set<WorkflowStep>().Add(new WorkflowStep
                {
                    WorkflowTemplateId = id,
                    StepOrder          = dto.StepOrder,
                    TaskTypeId         = dto.TaskTypeId,
                    DependsOnStepId    = dto.DependsOnStepId,
                    TriggerCondition   = dto.TriggerCondition?.Trim(),
                });
            }
        }

        await Db.SaveChangesAsync();
        return await GetByIdAsync(id);
    }

    public async Task<Result<WorkflowTemplateDto>> SetEmailActionsAsync(Guid id, List<WorkflowEmailActionUpsertDto> actions, Guid userId)
    {
        var template = await Db.Set<WorkflowTemplate>()
            .Include(t => t.TriggerEvent)
            .Include(t => t.EmailActions)
            .FirstOrDefaultAsync(t => t.Id == id);
        if (template == null) return Result<WorkflowTemplateDto>.Failure("NOT_FOUND", "Workflow template not found.");

        var eventDateFields = WorkflowEventCatalog.FieldsFor(template.TriggerEvent.EventName)
            .Where(f => f.Kind == WorkflowEventCatalog.KindDate)
            .Select(f => f.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var templateIds = actions.Select(a => a.EmailTemplateId)
            .Concat(actions.SelectMany(a => a.AttachmentTemplateIds))
            .Distinct()
            .ToList();
        var docTemplates = await Db.Set<DocumentTemplate>()
            .Where(t => templateIds.Contains(t.Id))
            .Select(t => new { t.Id, t.Name, t.Kind })
            .ToDictionaryAsync(t => t.Id);

        for (var i = 0; i < actions.Count; i++)
        {
            var a = actions[i];
            var label = string.IsNullOrWhiteSpace(a.Name) ? $"Email {i + 1}" : $"Email '{a.Name.Trim()}'";
            if (string.IsNullOrWhiteSpace(a.Name))
                return Fail($"Email {i + 1}: a name is required.");

            if (!docTemplates.TryGetValue(a.EmailTemplateId, out var emailTemplate))
                return Fail($"{label}: choose an email template.");
            if (emailTemplate.Kind == DocumentTemplateKind.Document)
                return Fail($"{label}: '{emailTemplate.Name}' is a document template. Choose an email template (Doc Library kind Email or Document & Email).");

            foreach (var attachmentId in a.AttachmentTemplateIds)
            {
                if (!docTemplates.TryGetValue(attachmentId, out var att))
                    return Fail($"{label}: an attachment template no longer exists.");
                if (att.Kind == DocumentTemplateKind.Email)
                    return Fail($"{label}: '{att.Name}' is an email-only template and can't be generated as an attachment.");
            }

            foreach (var docType in a.AttachExistingDocumentTypes)
                if (!Enum.TryParse<DocumentType>(docType, ignoreCase: true, out _))
                    return Fail($"{label}: '{docType}' is not a document type.");

            var toError = AutomatedEmailService.ValidateRecipientSpec(a.ToRecipients, required: true);
            if (toError != null) return Fail($"{label} To: {toError}");
            var ccError = AutomatedEmailService.ValidateRecipientSpec(a.CcRecipients, required: false);
            if (ccError != null) return Fail($"{label} CC: {ccError}");
            if (!string.IsNullOrWhiteSpace(a.ReplyTo))
            {
                var replyError = AutomatedEmailService.ValidateRecipientSpec(a.ReplyTo, required: false);
                if (replyError != null) return Fail($"{label} reply-to: {replyError}");
            }

            if (!string.IsNullOrWhiteSpace(a.TriggerCondition))
            {
                WorkflowEngineService.EvaluateCondition(a.TriggerCondition, new Dictionary<string, object>(), out var conditionError);
                if (conditionError != null)
                    return Fail($"{label} condition: {conditionError}. Use Field=Value, Field!=Value, Field=A|B, joined with &&.");
            }

            if (!string.IsNullOrWhiteSpace(a.SendDateFormula))
            {
                var parsed = DueDateFormulaParser.Parse(a.SendDateFormula);
                if (!parsed.IsSuccess)
                    return Fail($"{label} send date: {parsed.ErrorMessage}");
                if (!eventDateFields.Contains(parsed.Value!.VarName))
                    return Fail($"{label} send date: '{parsed.Value.VarName}' is not a date on {template.TriggerEvent.EventName}. Available: {string.Join(", ", eventDateFields.OrderBy(n => n))}.");
            }
        }

        var incomingIds = actions.Where(a => a.Id.HasValue).Select(a => a.Id!.Value).ToHashSet();
        var now = DateTime.UtcNow;
        foreach (var removed in template.EmailActions.Where(a => !incomingIds.Contains(a.Id)))
        {
            // Soft delete: queued emails keep their history and are skipped when due.
            removed.IsDeleted = true;
            removed.DeletedAt = now;
            removed.UpdatedAt = now;
        }

        for (var i = 0; i < actions.Count; i++)
        {
            var dto = actions[i];
            var entity = dto.Id.HasValue ? template.EmailActions.FirstOrDefault(a => a.Id == dto.Id.Value) : null;
            if (entity == null)
            {
                entity = new WorkflowEmailAction { WorkflowTemplateId = id, CreatedById = userId };
                Db.Set<WorkflowEmailAction>().Add(entity);
            }

            entity.Name                        = dto.Name.Trim();
            entity.StepOrder                   = dto.StepOrder > 0 ? dto.StepOrder : i + 1;
            entity.IsActive                    = dto.IsActive;
            entity.TriggerCondition            = string.IsNullOrWhiteSpace(dto.TriggerCondition) ? null : dto.TriggerCondition.Trim();
            entity.EmailTemplateId             = dto.EmailTemplateId;
            entity.Purpose                     = dto.Purpose;
            entity.ToRecipients                = dto.ToRecipients.Trim();
            entity.CcRecipients                = string.IsNullOrWhiteSpace(dto.CcRecipients) ? null : dto.CcRecipients.Trim();
            entity.ReplyTo                     = string.IsNullOrWhiteSpace(dto.ReplyTo) ? null : dto.ReplyTo.Trim();
            entity.AttachmentTemplateIds       = dto.AttachmentTemplateIds.Distinct().ToList();
            entity.AttachExistingDocumentTypes = dto.AttachExistingDocumentTypes.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            entity.SendMode                    = dto.SendMode;
            entity.SendDateFormula             = string.IsNullOrWhiteSpace(dto.SendDateFormula) ? null : dto.SendDateFormula.Trim();
            entity.OnlyIfPolicyActive          = dto.OnlyIfPolicyActive;
            entity.UpdatedAt                   = now;
        }

        await Db.SaveChangesAsync();
        return await GetByIdAsync(id);

        static Result<WorkflowTemplateDto> Fail(string message) => Result<WorkflowTemplateDto>.Failure("VALIDATION", message);
    }

    private static WorkflowTemplateListItemDto MapToListItem(WorkflowTemplate t) => new()
    {
        Id               = t.Id,
        Name             = t.Name,
        Description      = t.Description,
        IsActive         = t.IsActive,
        TriggerEventId   = t.TriggerEventId,
        TriggerEventName = t.TriggerEvent.EventName,
        EntityType       = t.EntityType,
        StepCount        = t.Steps.Count(s => !s.IsDeleted),
        EmailActionCount = t.EmailActions.Count(a => !a.IsDeleted),
        CreatedAt        = t.CreatedAt,
    };

    private static WorkflowTemplateDto MapToDto(WorkflowTemplate t) => new()
    {
        Id               = t.Id,
        Name             = t.Name,
        Description      = t.Description,
        IsActive         = t.IsActive,
        TriggerEventId   = t.TriggerEventId,
        TriggerEventName = t.TriggerEvent.EventName,
        EntityType       = t.EntityType,
        StepCount        = t.Steps.Count(s => !s.IsDeleted),
        EmailActionCount = t.EmailActions.Count(a => !a.IsDeleted),
        CreatedAt        = t.CreatedAt,
        EmailActions     = t.EmailActions
            .Where(a => !a.IsDeleted)
            .OrderBy(a => a.StepOrder)
            .Select(a => new WorkflowEmailActionDto
            {
                Id                          = a.Id,
                Name                        = a.Name,
                StepOrder                   = a.StepOrder,
                IsActive                    = a.IsActive,
                TriggerCondition            = a.TriggerCondition,
                EmailTemplateId             = a.EmailTemplateId,
                EmailTemplateName           = a.EmailTemplate?.Name ?? string.Empty,
                Purpose                     = a.Purpose,
                ToRecipients                = a.ToRecipients,
                CcRecipients                = a.CcRecipients,
                ReplyTo                     = a.ReplyTo,
                AttachmentTemplateIds       = a.AttachmentTemplateIds.ToList(),
                AttachExistingDocumentTypes = a.AttachExistingDocumentTypes.ToList(),
                SendMode                    = a.SendMode,
                SendDateFormula             = a.SendDateFormula,
                OnlyIfPolicyActive          = a.OnlyIfPolicyActive,
            }).ToList(),
        Steps            = t.Steps
            .Where(s => !s.IsDeleted)
            .OrderBy(s => s.StepOrder)
            .Select(s => new WorkflowStepDto
            {
                Id               = s.Id,
                StepOrder        = s.StepOrder,
                TaskTypeId       = s.TaskTypeId,
                TaskTypeName     = s.TaskType.Name,
                DependsOnStepId  = s.DependsOnStepId,
                TriggerCondition = s.TriggerCondition,
            }).ToList(),
    };
}
