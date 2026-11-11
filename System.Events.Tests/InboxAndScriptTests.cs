using System.Events.Data.Scripts;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;
using System.Text.RegularExpressions;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>The inbox keyed per consumer, and the table scripts matching the entities.</summary>
public sealed class InboxAndScriptTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact] // G1: the outbox's partition key and the index its ordering reads
	public void Scripts_DeclareThePartitionKeyAndItsIndex()
	{
		IEventTableScriptProvider[] providers = [new SqlServerEventTableScripts(), new PostgreSqlEventTableScripts(), new SqliteEventTableScripts()];
		foreach (IEventTableScriptProvider provider in providers)
		{
			string script = provider.GetCreateAllTablesScript();
			Assert.Contains("PartitionKey", script, StringComparison.Ordinal);
			Assert.Contains("IX_EventOutbox_PartitionKey", script, StringComparison.Ordinal);
		}
	}

	[Fact]
	public async Task TwoInboxConsumers_OfOneEvent_BothReceive()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IInboxStore inbox = scope.ServiceProvider.GetRequiredService<IInboxStore>();
		var shipped = new SqliteShipped { Reference = "C-3" };

		InboxReceiveResult billing = await inbox.ReceiveAsync(shipped, "billing");
		InboxReceiveResult shipping = await inbox.ReceiveAsync(shipped, "shipping");
		await inbox.CompleteAsync(CancellationToken.None, new CompletedInboxEvent(shipped.EventId, "billing"));

		Assert.NotEqual(EventStatus.DUPLICATE, billing.Status);
		Assert.NotEqual(EventStatus.DUPLICATE, shipping.Status);
		Assert.Equal(EventStatus.DUPLICATE, (await inbox.ReceiveAsync(shipped, "billing")).Status);
		Assert.Equal(EventStatus.PROCESSING, (await inbox.ReceiveAsync(shipped, "shipping")).Status);
	}

	[Fact]
	public async Task ConcurrentFirstReceive_IsReportedAsProcessing()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		var shipped = new SqliteShipped { Reference = "D-4" };
		using var start = new ManualResetEventSlim();

		async Task<InboxReceiveResult> ReceiveAsync()
		{
			await using AsyncServiceScope scope = provider.CreateAsyncScope();
			IInboxStore inbox = scope.ServiceProvider.GetRequiredService<IInboxStore>();
			start.Wait();
			return await inbox.ReceiveAsync(shipped, "billing");
		}

		Task<InboxReceiveResult> first = Task.Run(ReceiveAsync);
		Task<InboxReceiveResult> second = Task.Run(ReceiveAsync);
		start.Set();
		InboxReceiveResult[] results = await Task.WhenAll(first, second);

		Assert.Contains(results, result => result.Status == EventStatus.PROCESSING);
	}

	[Fact]
	public void SqliteDropScript_DropsTheTables()
	{
		using SqliteConnection connection = _database.OpenEventDatabase();
		Assert.Equal(6L, Count());

		using SqliteCommand drop = connection.CreateCommand();
		drop.CommandText = new SqliteEventTableScripts().GetDropAllTablesScript();
		drop.ExecuteNonQuery();

		Assert.Equal(0L, Count());

		long Count()
		{
			using SqliteCommand count = connection.CreateCommand();
			count.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name LIKE 'Event%'";
			return (long)count.ExecuteScalar()!;
		}
	}

	[Fact]
	public void SqlServerScript_DefaultsAndWidthsMatchTheEntities()
	{
		string script = new SqlServerEventTableScripts().GetCreateAllTablesScript();

		Assert.Contains("[Event].[EventDomain]", script, StringComparison.Ordinal);
		Assert.Contains("[Event].[EventInbox]", script, StringComparison.Ordinal);
		Assert.Contains("[Event].[EventOutbox]", script, StringComparison.Ordinal);
		Assert.Contains("[Event].[EventSnapshot]", script, StringComparison.Ordinal);
		Assert.Contains("[CorrelationId] NVARCHAR(100)", script, StringComparison.Ordinal);
		Assert.Contains("[CausationId] NVARCHAR(100)", script, StringComparison.Ordinal);
		Assert.Contains("[EventName] NVARCHAR(500)", script, StringComparison.Ordinal);
		Assert.Contains("[StreamName] NVARCHAR(500)", script, StringComparison.Ordinal);
		Assert.Contains("[Consumer] NVARCHAR(500)", script, StringComparison.Ordinal);
		Assert.Contains("PRIMARY KEY NONCLUSTERED ([KeyId], [Consumer])", script, StringComparison.Ordinal);
		Assert.DoesNotContain("NVARCHAR(64)", script, StringComparison.Ordinal);
	}

	[Fact]
	public void PostgreSqlScript_UsesTimestampTzAndTheEntityWidths()
	{
		string script = new PostgreSqlEventTableScripts().GetCreateAllTablesScript();

		Assert.Contains("TIMESTAMPTZ", script, StringComparison.Ordinal);
		Assert.DoesNotContain("WITHOUT TIME ZONE", script, StringComparison.Ordinal);
		Assert.Contains("\"CorrelationId\" VARCHAR(100)", script, StringComparison.Ordinal);
		Assert.Contains("\"EventName\" VARCHAR(500)", script, StringComparison.Ordinal);
		Assert.Contains("\"Consumer\" VARCHAR(500)", script, StringComparison.Ordinal);
		Assert.Contains("PRIMARY KEY (\"KeyId\", \"Consumer\")", script, StringComparison.Ordinal);
	}

	[Fact]
	public void SqliteScript_KeysTheInboxPerConsumer_AndNumbersEveryRowOnce()
	{
		string script = new SqliteEventTableScripts().GetCreateAllTablesScript();

		Assert.Contains("UNIQUE (\"KeyId\", \"Consumer\")", script, StringComparison.Ordinal);
		Assert.Equal(4, script.Split("\"Sequence\" INTEGER PRIMARY KEY AUTOINCREMENT").Length - 1);
		Assert.DoesNotContain("TRIGGER", script, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData("SqlServer")]
	[InlineData("PostgreSql")]
	[InlineData("Sqlite")]
	public void Scripts_IndexTheSnapshotsAndDropTheRedundantIndexes(string dialect)
	{
		string script = dialect switch
		{
			"SqlServer" => new SqlServerEventTableScripts().GetCreateAllTablesScript(),
			"PostgreSql" => new PostgreSqlEventTableScripts().GetCreateAllTablesScript(),
			_ => new SqliteEventTableScripts().GetCreateAllTablesScript(),
		};
		string normalized = script.Replace("\"", "]", StringComparison.Ordinal);

		Assert.Contains("IX_EventSnapshot_OwnerId_StreamVersion", script, StringComparison.Ordinal);
		Assert.DoesNotContain("IX_EventDomain_StreamId]", normalized, StringComparison.Ordinal);
		Assert.DoesNotContain("_Status_NextAttemptOn", script, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData("SqlServer")]
	[InlineData("PostgreSql")]
	[InlineData("Sqlite")]
	public void Scripts_CarryEveryObjectOfTheEventStore(string dialect)
	{
		IEventTableScriptProvider provider = dialect switch
		{
			"SqlServer" => EventTableScriptProviders.SqlServer,
			"PostgreSql" => EventTableScriptProviders.PostgreSql,
			_ => EventTableScriptProviders.Sqlite,
		};
		string create = Normalize(provider.GetCreateAllTablesScript());
		string drop = provider.GetDropAllTablesScript();

		Assert.Equal(4, create.Split("]EventVersion] ").Length - 1);
		Assert.Contains("]EventSubscriptions]", create, StringComparison.Ordinal);
		Assert.Contains("]EventSubscriptionDeadLetters]", create, StringComparison.Ordinal);
		Assert.Contains("IX_EventSubscriptionDeadLetters_CreatedOn", create, StringComparison.Ordinal);
		Assert.Contains("IX_EventSnapshot_OwnerId_StreamVersion", create, StringComparison.Ordinal);
		Assert.Contains("EventSubscriptionDeadLetters", drop, StringComparison.Ordinal);
		Assert.Contains("EventSubscriptions", drop, StringComparison.Ordinal);
		if (dialect != "Sqlite")
		{
			// The subscription tables stay in schema Event whatever the schema given; the event tables follow it.
			string ledger = Normalize(provider.GetCreateAllTablesScript("Ledger"));
			Assert.Contains("]Ledger].]EventDomain]", ledger, StringComparison.Ordinal);
			Assert.Contains("]Event].]EventSubscriptions]", ledger, StringComparison.Ordinal);
			Assert.Contains("]Event].]EventSubscriptionDeadLetters]", ledger, StringComparison.Ordinal);
			Assert.DoesNotContain("]Ledger].]EventSubscriptions]", ledger, StringComparison.Ordinal);
		}

		switch (dialect)
		{
			case "SqlServer":
				Assert.Contains("]CommitToken] ROWVERSION NOT NULL", create, StringComparison.Ordinal);
				Assert.Contains("IX_EventDomain_CommitToken", create, StringComparison.Ordinal);
				break;
			case "PostgreSql":
				Assert.Contains("]CommitToken] XID8 NOT NULL DEFAULT pg_current_xact_id()", create, StringComparison.Ordinal);
				Assert.Contains("IX_EventDomain_CommitToken", create, StringComparison.Ordinal);
				break;
			default:
				Assert.DoesNotContain("CommitToken", create, StringComparison.Ordinal);
				Assert.Equal(4, create.Split("]Sequence] INTEGER PRIMARY KEY AUTOINCREMENT").Length - 1);
				break;
		}
	}

	private static string Normalize(string script) =>
		script.Replace("\"", "]", StringComparison.Ordinal).Replace("[", "]", StringComparison.Ordinal);

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData(" ")]
	[InlineData("Event]; DROP TABLE [Users]; --")]
	[InlineData("Event\"")]
	[InlineData("Event'")]
	public void Scripts_InvalidName_Throws(string? name)
	{
		foreach (IEventTableScriptProvider provider in new[] { EventTableScriptProviders.SqlServer, EventTableScriptProviders.PostgreSql, EventTableScriptProviders.Sqlite })
		{
			Assert.ThrowsAny<ArgumentException>(() => provider.GetCreateAllTablesScript(eventInbox: name!));
			Assert.ThrowsAny<ArgumentException>(() => provider.GetDropAllTablesScript(schema: name!));
		}
	}

	[Fact]
	public void SqlServerScript_ClustersOnSequence()
	{
		string script = new SqlServerEventTableScripts().GetCreateAllTablesScript();

		Assert.Equal(3, Regex.Count(script, @"\[KeyId\] UNIQUEIDENTIFIER NOT NULL PRIMARY KEY NONCLUSTERED"));
		foreach (string table in new[] { "EventDomain", "EventInbox", "EventOutbox", "EventSnapshot" })
		{
			Assert.Contains($"CREATE UNIQUE CLUSTERED INDEX [IX_{table}_Sequence] ON [Event].[{table}] ([Sequence])", script, StringComparison.Ordinal);
		}
	}
}
