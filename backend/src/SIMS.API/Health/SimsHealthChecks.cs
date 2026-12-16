using Microsoft.AspNetCore.Diagnostics.HealthChecks;

namespace SIMS.API.Health;

public static class SimsHealthChecks
{
    public const string ReadinessTag = "ready";
    public const string ReadinessCheckName = "sims_dependencies";

    public static IServiceCollection AddSimsHealthChecks(this IServiceCollection services)
    {
        services
            .AddHealthChecks()
            .AddCheck<SimsReadinessHealthCheck>(ReadinessCheckName, tags: [ReadinessTag]);

        return services;
    }

    public static WebApplication MapSimsHealthChecks(this WebApplication app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
        }).AllowAnonymous();

        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains(ReadinessTag),
        }).AllowAnonymous();

        // Which build is serving: deploy and rollback smoke tests wait for this to
        // match the image they just deployed, so an old container can't pass for a new one.
        var buildSha = Environment.GetEnvironmentVariable("BUILD_SHA") ?? "unknown";
        app.MapGet("/health/version", () => Results.Ok(new { sha = buildSha }))
            .AllowAnonymous()
            .ExcludeFromDescription();

        return app;
    }
}
