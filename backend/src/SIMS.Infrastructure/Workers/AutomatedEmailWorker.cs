using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SIMS.Application.Interfaces.Services;

namespace SIMS.Infrastructure.Workers;

/// <summary>
/// Builds and sends the emails queued by workflow email actions once they are due: straight
/// after the triggering event for "send now" rules, and on the send date (8 AM Eastern) for
/// formula-dated rules such as <c>ExpirationDate-90d</c>. Turn off with AutomatedEmail:Enabled=false.
/// </summary>
public class AutomatedEmailWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _config;
    private readonly ILogger<AutomatedEmailWorker> _logger;

    public AutomatedEmailWorker(IServiceScopeFactory scopeFactory, IConfiguration config, ILogger<AutomatedEmailWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _config = config;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.Equals(_config["AutomatedEmail:Enabled"], "false", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogInformation("Automated email worker is disabled (AutomatedEmail:Enabled=false).");
            return;
        }

        var interval = TimeSpan.FromSeconds(
            int.TryParse(_config["AutomatedEmail:PollSeconds"], out var seconds) && seconds >= 15 ? seconds : 120);
        _logger.LogInformation("Automated email worker started. Polling every {Seconds}s.", interval.TotalSeconds);

        // Let startup (migrations, seeding) finish first.
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<IAutomatedEmailService>();
                var processed = await service.ProcessDueAsync(DateTime.UtcNow, stoppingToken);
                if (processed > 0)
                    _logger.LogInformation("Automated email worker processed {Count} email(s).", processed);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Unhandled error in automated email worker.");
            }

            await Task.Delay(interval, stoppingToken);
        }
    }
}
