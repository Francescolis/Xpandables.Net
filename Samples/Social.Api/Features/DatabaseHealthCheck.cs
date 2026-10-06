using Microsoft.Extensions.Diagnostics.HealthChecks;

using Npgsql;

namespace Social.Api.Features;

/// <summary>Healthy when the database answers.</summary>
internal sealed class DatabaseHealthCheck(NpgsqlDataSource dataSource) : IHealthCheck
{
	public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
	{
		try
		{
			await using NpgsqlCommand command = dataSource.CreateCommand("SELECT 1");
			_ = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
			return HealthCheckResult.Healthy();
		}
		catch (NpgsqlException exception)
		{
			return HealthCheckResult.Unhealthy("The database does not answer.", exception);
		}
	}
}
