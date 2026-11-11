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
using System.Diagnostics;
using System.Events.Data.Scripts;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>H2: the domain and outbox rows keep the W3C trace context of the activity current when they were written.</summary>
public sealed class TraceContextStorageTests : IDisposable
{
	private static readonly ActivitySource Caller = new("Xpandables.Events.Tests.Storage");
	private const string DomainTrace = "SELECT \"TraceParent\", \"TraceState\" FROM \"EventDomain\"";
	private const string OutboxTrace = "SELECT \"TraceParent\", \"TraceState\" FROM \"EventOutbox\"";

	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	private static ActivityListener Listen()
	{
		var listener = new ActivityListener
		{
			ShouldListenTo = source => source.Name == "Xpandables.Events.Tests.Storage",
			Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
		};
		ActivitySource.AddActivityListener(listener);
		return listener;
	}

	private async Task AppendAsync(ServiceProvider provider)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		Guid streamId = Guid.CreateVersion7();
		await scope.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(new AppendRequest
		{
			StreamId = streamId,
			Events = [new SqliteDeposited { StreamId = streamId, Amount = 1m }],
			ExpectedVersion = -1,
		});
	}

	private static async Task EnqueueAsync(ServiceProvider provider)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync([new SqliteShipped { Reference = "T-1" }]);
	}

	private (string? Parent, string? State) ReadSingle(string sql)
	{
		using SqliteConnection connection = _database.OpenEventDatabase();
		using SqliteCommand command = connection.CreateCommand();
		command.CommandText = sql;
		using SqliteDataReader reader = command.ExecuteReader();
		Assert.True(reader.Read());
		(string?, string?) row = (reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1));
		Assert.False(reader.Read());
		return row;
	}

	[Fact]
	public async Task AppendAndEnqueue_KeepTheCurrentTraceContext()
	{
		using ActivityListener listener = Listen();
		await using ServiceProvider provider = _database.CreateProvider();
		string expected;
		using (Activity activity = Caller.StartActivity("request")!)
		{
			activity.TraceStateString = "vendor=one";
			expected = activity.Id!;
			await AppendAsync(provider);
			await EnqueueAsync(provider);
		}

		Assert.Equal((expected, "vendor=one"), ReadSingle(DomainTrace));
		Assert.Equal((expected, "vendor=one"), ReadSingle(OutboxTrace));
		Assert.Equal(55, expected.Length);
	}

	[Fact]
	public async Task WithoutAnActivity_NothingIsKept()
	{
		await using ServiceProvider provider = _database.CreateProvider();

		await AppendAsync(provider);
		await EnqueueAsync(provider);

		Assert.Equal((null, null), ReadSingle(DomainTrace));
		Assert.Equal((null, null), ReadSingle(OutboxTrace));
	}

	[Fact]
	public async Task ATraceStateWiderThanTheColumn_IsNotKept()
	{
		using ActivityListener listener = Listen();
		await using ServiceProvider provider = _database.CreateProvider();
		string expected;
		using (Activity activity = Caller.StartActivity("request")!)
		{
			activity.TraceStateString = "k=" + new string('v', 255);
			expected = activity.Id!;
			await EnqueueAsync(provider);
		}

		Assert.Equal((expected, null), ReadSingle(OutboxTrace));
	}

	[Fact]
	public void Scripts_AddTheTraceColumns_ToTheDomainAndOutboxTablesOnly()
	{
		static int Occurrences(string script, string text) =>
			(script.Length - script.Replace(text, string.Empty, StringComparison.Ordinal).Length) / text.Length;

		string sqlServer = new SqlServerEventTableScripts().GetCreateAllTablesScript();
		string postgreSql = new PostgreSqlEventTableScripts().GetCreateAllTablesScript();
		string sqlite = new SqliteEventTableScripts().GetCreateAllTablesScript();

		Assert.Equal(2, Occurrences(sqlServer, "[TraceParent] VARCHAR(55) NULL,"));
		Assert.Equal(2, Occurrences(sqlServer, "[TraceState] VARCHAR(256) NULL,"));
		Assert.Equal(2, Occurrences(postgreSql, "\"TraceParent\" VARCHAR(55) NULL,"));
		Assert.Equal(2, Occurrences(postgreSql, "\"TraceState\" VARCHAR(256) NULL,"));
		Assert.Equal(2, Occurrences(sqlite, "\"TraceParent\" TEXT NULL,"));
		Assert.Equal(2, Occurrences(sqlite, "\"TraceState\" TEXT NULL,"));
	}
}
