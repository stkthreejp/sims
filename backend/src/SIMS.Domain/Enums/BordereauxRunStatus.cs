namespace SIMS.Domain.Enums;

public enum BordereauxRunStatus
{
    Draft = 1,
    ValidationFailed = 2,
    Generated = 3,
    /// <summary>
    /// Sent to the carrier. Terminal: the run's rows are stamped in the reported-items
    /// ledger so they never appear on another run, and its files can't be regenerated.
    /// </summary>
    Submitted = 4,
}
