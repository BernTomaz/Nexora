using Microsoft.Extensions.Diagnostics.HealthChecks;
using Nexora.Infrastructure.Persistence;

namespace Nexora.Api;

internal sealed class DatabaseHealthCheck(NexoraDbContext dbContext) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var canConnect = await dbContext.Database.CanConnectAsync(cancellationToken);
        return canConnect ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
    }
}
