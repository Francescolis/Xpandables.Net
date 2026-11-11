using System.Data.Common;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>E5: a commit the provider fails has an unknown outcome; callbacks after the commit are awaited and logged.</summary>
public sealed class DataTransactionOutcomeTests
{
	[Fact]
	public async Task CommitAsync_ProviderFails_ThrowsOutcomeUnknown_WithoutRollback()
	{
		var provider = new ScriptedTransaction(new TimeoutException("connection lost"));
		var transaction = new DataTransaction(provider);
		bool ran = false;
		transaction.OnCommitted(() => ran = true);

		DataCommitOutcomeUnknownException exception = await Assert.ThrowsAsync<DataCommitOutcomeUnknownException>(() => transaction.CommitAsync());

		Assert.IsType<TimeoutException>(exception.InnerException);
		Assert.True(transaction.IsCompleted);
		Assert.False(transaction.IsCommitted);
		Assert.False(transaction.IsRolledBack);
		Assert.False(ran);
		await Assert.ThrowsAsync<InvalidOperationException>(() => transaction.RollbackAsync());
		await transaction.DisposeAsync();
		Assert.Equal(0, provider.Rollbacks);
	}

	[Fact]
	public void Commit_ProviderFails_ThrowsOutcomeUnknown()
	{
		var provider = new ScriptedTransaction(new TimeoutException("connection lost"));
		using var transaction = new DataTransaction(provider);

		Assert.Throws<DataCommitOutcomeUnknownException>(transaction.Commit);
		Assert.Throws<InvalidOperationException>(() => transaction.OnCommitted(() => { }));
		Assert.Equal(0, provider.Rollbacks);
	}

	[Fact]
	public async Task CommitAsync_DoesNotPassTheCallersToken()
	{
		var provider = new ScriptedTransaction();
		using var cancellation = new CancellationTokenSource();
		var transaction = new DataTransaction(provider);

		await transaction.CommitAsync(cancellation.Token);

		Assert.False(provider.CommitToken.CanBeCanceled);
		Assert.True(transaction.IsCommitted);
	}

	[Fact]
	public async Task Callbacks_RunAfterTheCommit_InOrder_AsyncOnesWithTheCallersToken()
	{
		var provider = new ScriptedTransaction();
		using var cancellation = new CancellationTokenSource();
		var transaction = new DataTransaction(provider);
		List<string> order = [];
		CancellationToken received = default;
		transaction.OnCommitted(() => order.Add("sync"));
		transaction.OnCommitted(async token =>
		{
			await Task.Yield();
			received = token;
			order.Add("async");
		});

		await transaction.CommitAsync(cancellation.Token);

		Assert.Equal(["sync", "async"], order);
		Assert.Equal(cancellation.Token, received);
	}

	[Fact]
	public async Task FailingCallback_IsLoggedAsAnError_AndTheOthersRun()
	{
		var logs = new CapturingLoggerProvider();
		using ILoggerFactory factory = LoggerFactory.Create(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
		var transaction = new DataTransaction(new ScriptedTransaction(), logger: factory.CreateLogger<DataTransaction>());
		var failure = new InvalidOperationException("callback failed");
		bool second = false;
		transaction.OnCommitted(_ => ValueTask.FromException(failure));
		transaction.OnCommitted(() => second = true);

		await transaction.CommitAsync();

		Assert.True(second);
		var entry = Assert.Single(logs.Entries, entry => entry.Level == LogLevel.Error);
		Assert.Equal(30, entry.EventId.Id);
		Assert.Same(failure, entry.Exception);
	}

	[Fact]
	public async Task Scope_LogsItsTransactionsThroughItsLoggerFactory_AndJoinedHandlesForwardAsyncCallbacks()
	{
		var logs = new CapturingLoggerProvider();
		using ILoggerFactory factory = LoggerFactory.Create(builder => builder.AddProvider(logs));
		await using var scope = new DataConnectionScope(new SqliteConnection("Data Source=:memory:"), SqlDialect.SQLite,
			new DataConnectionScopeOptions { LoggerFactory = factory });
		bool joinedRan = false;

		await using (IDataTransaction outer = await scope.BeginTransactionAsync())
		{
			await using (IDataTransaction joined = await scope.BeginTransactionAsync())
			{
				joined.OnCommitted(_ =>
				{
					joinedRan = true;
					return ValueTask.CompletedTask;
				});
				await joined.CommitAsync();
			}

			outer.OnCommitted(() => throw new InvalidOperationException("callback failed"));
			await outer.CommitAsync();
		}

		Assert.True(joinedRan);
		Assert.Contains(logs.Entries, entry => entry.Level == LogLevel.Error && entry.Category.EndsWith(nameof(DataTransaction), StringComparison.Ordinal));
	}

	[Fact]
	public async Task CommitAsync_ProviderFails_AndReleaseFails_StillThrowsOutcomeUnknown()
	{
		int calls = 0;
		var transaction = new DataTransaction(new ScriptedTransaction(new TimeoutException("connection lost")), onCompleted: () =>
		{
			calls++;
			throw new InvalidOperationException("release failed");
		});

		await Assert.ThrowsAsync<DataCommitOutcomeUnknownException>(() => transaction.CommitAsync());

		Assert.Equal(1, calls);
	}

	[Fact]
	public async Task CommitAsync_Durable_CompletionFailure_IsNotThrown_AndCallbacksRun()
	{
		int calls = 0;
		var transaction = new DataTransaction(new ScriptedTransaction(), onCompleted: () =>
		{
			calls++;
			throw new InvalidOperationException("release failed");
		});
		bool ran = false;
		transaction.OnCommitted(() => ran = true);

		await transaction.CommitAsync();

		Assert.Equal(1, calls);
		Assert.True(transaction.IsCommitted);
		Assert.True(ran);
	}

	[Fact]
	public void Commit_Durable_CompletionFailure_IsNotThrown_AndCallbacksRun()
	{
		var transaction = new DataTransaction(new ScriptedTransaction(), onCompleted: () => throw new InvalidOperationException("release failed"));
		bool ran = false;
		transaction.OnCommitted(() => ran = true);

		transaction.Commit();

		Assert.True(transaction.IsCommitted);
		Assert.True(ran);
	}

	[Fact]
	public async Task ProviderScope_OfAnUnconfiguredName_LogsThroughTheContainersLoggerFactory()
	{
		using var database = new SharedSqliteDatabase();
		IConfiguration configuration = new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Other"] = $"{database.ConnectionString};Provider=Microsoft.Data.Sqlite" })
			.Build();
		var logs = new CapturingLoggerProvider();
		var services = new ServiceCollection();
		services.AddSingleton(configuration);
		services.AddLogging(builder => builder.AddProvider(logs));
		services.AddXDataConnectionFactoryProvider();
		services.AddXDataConnectionScopeFactoryProvider();
		using ServiceProvider provider = services.BuildServiceProvider();

		await using (IDataConnectionScope scope = provider.GetRequiredService<IDataConnectionScopeFactoryProvider>().CreateScope("Other"))
		{
			await using IDataTransaction transaction = await scope.BeginTransactionAsync();
			transaction.OnCommitted(() => throw new InvalidOperationException("callback failed"));
			await transaction.CommitAsync();
		}

		Assert.Contains(logs.Entries, entry => entry.Level == LogLevel.Error && entry.EventId.Id == 30);
	}

	/// <summary>A provider transaction that commits or fails as told, and records its rollbacks and the commit's token.</summary>
	private sealed class ScriptedTransaction(Exception? commitFailure = null) : DbTransaction
	{
		public int Rollbacks { get; private set; }

		public CancellationToken CommitToken { get; private set; } = new(canceled: true);

		public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;

		protected override DbConnection? DbConnection => null;

		public override void Commit()
		{
			if (commitFailure is not null)
			{
				throw commitFailure;
			}
		}

		public override Task CommitAsync(CancellationToken cancellationToken = default)
		{
			CommitToken = cancellationToken;
			return commitFailure is null ? Task.CompletedTask : Task.FromException(commitFailure);
		}

		public override void Rollback() => Rollbacks++;

		public override Task RollbackAsync(CancellationToken cancellationToken = default)
		{
			Rollbacks++;
			return Task.CompletedTask;
		}
	}
}
