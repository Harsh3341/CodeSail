using System.Data.Common;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CodeSail.Api.Repositories;

internal sealed class PostgresHealthCheck(DbDataSource source) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await using DbCommand command = source.CreateCommand("""
            SELECT execution_name, azure_managed FROM "Deployment" LIMIT 1
            """);
        await command.ExecuteScalarAsync(cancellationToken);
        return HealthCheckResult.Healthy();
    }
}
