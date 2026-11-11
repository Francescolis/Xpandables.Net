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
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Events.IntegrationTests.Support;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.IntegrationTests;

/// <summary>H2: the domain and outbox tables keep a full traceparent and a 256-character tracestate on the servers.</summary>
public abstract class TraceContextTests(EventsFixture fixture)
{
	private static readonly ActivitySource Caller = new("Xpandables.Events.IntegrationTests.Trace");

	protected EventsFixture Fixture { get; } = fixture;

	[Fact]
	public async Task AppendAndEnqueue_KeepTheW3CTraceContext()
	{
		using var listener = new ActivityListener
		{
			ShouldListenTo = source => source.Name == "Xpandables.Events.IntegrationTests.Trace",
			Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
		};
		ActivitySource.AddActivityListener(listener);
		await using ServiceProvider provider = Fixture.CreateProvider();
		Guid streamId = Guid.CreateVersion7();
		var shipped = new IntegrationShipped { Reference = $"trace-{streamId:N}" };
		string traceState = "k=" + new string('v', 254);
		string traceParent;

		using (Activity activity = Caller.StartActivity("request")!)
		{
			activity.TraceStateString = traceState;
			traceParent = activity.Id!;
			await using AsyncServiceScope scope = provider.CreateAsyncScope();
			await scope.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(new AppendRequest
			{
				StreamId = streamId,
				Events = [new IntegrationDeposited { StreamId = streamId, Amount = 1m }],
				ExpectedVersion = -1,
			});
			await scope.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync([shipped]);
		}

		Assert.Equal((traceParent, traceState), await ReadAsync("EventDomain", "StreamId", streamId));
		Assert.Equal((traceParent, traceState), await ReadAsync("EventOutbox", "KeyId", shipped.EventId));
	}

	private async Task<(string? Parent, string? State)> ReadAsync(string table, string key, Guid id)
	{
		await using DbDataSource dataSource = Fixture.OpenDataSource();
		await using DbConnection connection = await dataSource.OpenConnectionAsync();
		await using DbCommand command = connection.CreateCommand();
		command.CommandText = Fixture.DatabaseDialect == SqlDialect.SqlServer
			? $"SELECT [TraceParent], [TraceState] FROM [Event].[{table}] WHERE [{key}] = @id"
			: $"SELECT \"TraceParent\", \"TraceState\" FROM \"Event\".\"{table}\" WHERE \"{key}\" = @id";
		DbParameter parameter = command.CreateParameter();
		parameter.ParameterName = "@id";
		parameter.Value = id;
		command.Parameters.Add(parameter);
		await using DbDataReader reader = await command.ExecuteReaderAsync();
		Assert.True(await reader.ReadAsync());
		return (reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1));
	}
}

public sealed class SqlServerTraceContextTests(SqlServerEventsFixture fixture) : TraceContextTests(fixture), IClassFixture<SqlServerEventsFixture>;

public sealed class PostgreSqlTraceContextTests(PostgreSqlEventsFixture fixture) : TraceContextTests(fixture), IClassFixture<PostgreSqlEventsFixture>;
