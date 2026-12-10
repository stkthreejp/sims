namespace SIMS.Application.Interfaces.Services;

public interface ITaskNotificationService
{
    Task SendAssignmentNotificationsAsync(CancellationToken ct = default);
    /// <summary>Emails the new assignee of a task that was reassigned since their last assignment email.</summary>
    Task SendReassignmentNotificationsAsync(CancellationToken ct = default);
    Task SendReminderNotificationsAsync(CancellationToken ct = default);
    Task SendOverdueNotificationsAsync(CancellationToken ct = default);
    Task SendMorningDigestAsync(CancellationToken ct = default);
}
