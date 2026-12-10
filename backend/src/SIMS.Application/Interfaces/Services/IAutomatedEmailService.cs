using SIMS.Application.Common;
using SIMS.Application.DTOs.Tasks;
using SIMS.Domain.Enums;

namespace SIMS.Application.Interfaces.Services;

/// <summary>
/// Builds and sends the emails that workflow email actions queue (see <c>AutomatedEmail</c>),
/// and lets admins see, cancel and retry them.
/// </summary>
public interface IAutomatedEmailService
{
    /// <summary>Processes every pending email whose send time has passed. Returns how many were processed.</summary>
    Task<int> ProcessDueAsync(DateTime nowUtc, CancellationToken ct = default);

    Task<List<AutomatedEmailDto>> GetAsync(AutomatedEmailStatus? status, Guid? policyId, int take = 200);
    Task<Result<AutomatedEmailDto>> CancelAsync(Guid id);
    /// <summary>Puts a failed, skipped or cancelled email back in the queue to be processed now.</summary>
    Task<Result<AutomatedEmailDto>> RetryAsync(Guid id);
}

/// <summary>When scheduled (formula-dated) automated emails go out on their send date.</summary>
public static class AutomatedEmailSchedule
{
    /// <summary>13:00 UTC = 8 AM Eastern (9 AM during daylight saving).</summary>
    public const int SendHourUtc = 13;
}
