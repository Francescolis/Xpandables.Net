using System.Data;
using System.Events.Data;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace System.Events.Tests;

/// <summary>A failed savepoint rollback does not hide the insert failure it was undoing.</summary>
public sealed class SavepointTests
{
	[Fact]
	public async Task FailedSavepointRollback_KeepsTheInsertFailure()
	{
		var failure = new SqliteException("NOT NULL constraint failed: EventInbox.Consumer", 19);
		var rollback = new InvalidOperationException("rollback failed");
		IDataTransaction savepoint = Stub.Of<IDataTransaction>((method, _) => method.Name switch
		{
			nameof(IDataTransaction.RollbackAsync) => Task.FromException(rollback),
			nameof(IAsyncDisposable.DisposeAsync) => ValueTask.CompletedTask,
			_ => throw new NotSupportedException(method.Name),
		});
		IDataConnectionScope connection = Stub.Of<IDataConnectionScope>((method, _) =>
			method.Name == nameof(IDataConnectionScope.BeginSavepointAsync)
				? Task.FromResult(savepoint)
				: throw new NotSupportedException(method.Name));
		IDataRepository<DataEventInbox> repository = Stub.Of<IDataRepository<DataEventInbox>>((method, _) => method.Name switch
		{
			"QueryFirstOrDefaultAsync" => Task.FromResult<DataEventInbox?>(null),
			"InsertAsync" => Task.FromException<int>(failure),
			_ => throw new NotSupportedException(method.Name),
		});
		IDataUnitOfWork unitOfWork = Stub.Of<IDataUnitOfWork>((method, _) => method.Name switch
		{
			"get_HasActiveTransaction" => true,
			"get_CurrentTransaction" => Stub.Of<IDataTransaction>((member, _) => member.Name == "get_IsCompleted"
				? false
				: throw new NotSupportedException(member.Name)),
			"get_ConnectionScope" => connection,
			"GetRepository" => repository,
			_ => throw new NotSupportedException(method.Name),
		});
		using var database = new SqliteEventsDatabase();
		await using ServiceProvider provider = database.CreateProvider();
		var logger = new ListLogger<InboxStore<DataEventInbox>>();
		var inbox = new InboxStore<DataEventInbox>(unitOfWork, provider.GetRequiredService<IEventConverterProvider>(), logger: logger);

		// Thrown as is, so that a retry (which looks for a DbException) still recognises it; the rollback failure is logged.
		SqliteException thrown = await Assert.ThrowsAsync<SqliteException>(() =>
			inbox.ReceiveAsync(new SqliteShipped { Reference = "sp" }, "billing"));

		Assert.Same(failure, thrown);
		Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Error);
	}
}
