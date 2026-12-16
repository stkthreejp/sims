namespace SIMS.Domain.Entities;

public class QuoteUWWriteupCondition : BaseEntity
{
    public Guid WriteupId { get; set; }
    public string Text { get; set; } = string.Empty;
    public bool Required { get; set; } = true;
    public bool Satisfied { get; set; } = false;
    public int SortOrder { get; set; }

    // Subjectivity tracking (WS13a). A condition that is not satisfied at bind stays open on the
    // policy as a subjectivity until it is cleared; Required conditions block the bind unless an
    // authority approval lets the quote bind subject to them.
    public DateOnly? DueDate { get; set; }
    public DateTime? SatisfiedAt { get; set; }
    public Guid? SatisfiedById { get; set; }
    public string? SatisfiedByName { get; set; }
    public string? ClearanceNote { get; set; }

    public QuoteUWWriteup Writeup { get; set; } = null!;
}
