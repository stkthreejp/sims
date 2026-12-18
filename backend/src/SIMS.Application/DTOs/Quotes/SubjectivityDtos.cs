namespace SIMS.Application.DTOs.Quotes;

/// <summary>A quote condition tracked as a subjectivity until it is cleared (WS13a).</summary>
public record SubjectivityDto(
    Guid Id,
    Guid QuoteId,
    string Text,
    bool Required,
    bool Satisfied,
    DateOnly? DueDate,
    bool IsOverdue,
    DateTime? SatisfiedAt,
    string? SatisfiedByName,
    string? ClearanceNote,
    int SortOrder);

public record UpdateSubjectivityClearanceRequest(bool Satisfied, string? Note, DateOnly? DueDate);

public record OpenSubjectivityReportRowDto(
    Guid PolicyId,
    string PolicyNumber,
    string InsuredName,
    string? AgentName,
    DateOnly PolicyEffectiveDate,
    Guid QuoteId,
    Guid SubjectivityId,
    string Text,
    bool Required,
    DateOnly? DueDate,
    int? DaysOverdue);

/// <summary>One thing that stands in the way of binding a quote.</summary>
/// <param name="Kind">Checklist, Subjectivity or License.</param>
/// <param name="CanBindSubjectTo">True when an authority approval can let the quote bind with this still open; licensing never can.</param>
public record BindRequirementIssueDto(string Code, string Kind, string Label, string Message, bool CanBindSubjectTo);

public record BindRequirementsDto(
    bool CanBind,
    bool CanBindSubjectTo,
    IReadOnlyList<BindRequirementIssueDto> Issues);
