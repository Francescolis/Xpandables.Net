/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Data.Common;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace System.Data;

/// <summary>Opens a connection of a database and runs its dialect's ping (<see cref="SqlDialectDefinition.PingCommandText"/>).</summary>
internal sealed class DataHealthCheck(IServiceProvider provider, object? key) : IHealthCheck
{
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "Any failure of the database is the check's answer.")]
	[Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
		Justification = "The dialect's constant ping statement.")]
	public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(context);
		try
		{
			IDataConnectionFactory factory = key is null
				? provider.GetRequiredService<IDataConnectionFactory>()
				: provider.GetRequiredKeyedService<IDataConnectionFactory>(key);
			SqlDialectDefinition dialect = (key is null
				? provider.GetService<DataDatabaseDialect>()
				: provider.GetKeyedService<DataDatabaseDialect>(key))?.Definition ?? SqlDialectDefinition.Of(factory.Dialect);
			if (dialect.Dialect != factory.Dialect)
			{
				// Its ping could answer, but no SQL the database's repositories write would.
				return new HealthCheckResult(context.Registration.FailureStatus,
					$"The SQL dialect definition '{dialect.GetType().Name}' writes {dialect.Dialect}, but the database is {factory.Dialect}.");
			}

			DbConnection connection = await factory.CreateOpenConnectionAsync(cancellationToken).ConfigureAwait(false);
			await using (connection.ConfigureAwait(false))
			{
				DbCommand command = connection.CreateCommand();
				await using (command.ConfigureAwait(false))
				{
					command.CommandText = dialect.PingCommandText;
					_ = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
				}
			}

			return HealthCheckResult.Healthy();
		}
		catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
		{
			return new HealthCheckResult(context.Registration.FailureStatus, "The database did not answer its ping.", exception);
		}
	}
}
