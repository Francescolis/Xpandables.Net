using System.Data;
using System.Data.Common;
using System.Events.Data;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>
/// Deferred minor E2b-4 (owner: detect the SQL Server errors). Under a snapshot (SQL Server SNAPSHOT, PostgreSQL
/// REPEATABLE READ or SERIALIZABLE) the re-read after a refused insert cannot see the winner, and SqlClient sets no
/// <c>SqlState</c>: the error number SqlClient puts in <c>Exception.Data["HelpLink.EvtID"]</c> says the key was taken.
/// The provider's exception is simulated over SQLite, with the <c>Data</c> entries SqlClient writes; SQLite's SERIALIZABLE
/// stands for the snapshot level. The integration tests run the real SQL Server race. Outside a transaction, the re-read
/// sees the winner: an inbox receive that loses the race reports the winner's state.
/// </summary>
public sealed class EventStoreSqlServerRaceTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Theory]
	[InlineData("2601")] // duplicate key in the (StreamId, StreamVersion) unique index
	[InlineData("3960")] // snapshot isolation update conflict
	public async Task Append_UnderASnapshot_RefusedWithTheRaceError_ThrowsTheConcurrencyException(string errorNumber)
	{
		var race = new RaceSwitch();
		await using ServiceProvider provider = Build(race);
		Guid id = await StreamAtVersionZeroAsync(provider);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IDataTransaction transaction = await EventUnitOfWork(scope).BeginTransactionAsync(IsolationLevel.Serializable);

		race.Arm(errorNumber);
		EventStreamConcurrencyException conflict = await Assert.ThrowsAsync<EventStreamConcurrencyException>(
			() => Events(scope).AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = 0 }));

		Assert.IsType<SqlServerLikeException>(conflict.InnerException);
		Assert.Null(conflict.ActualVersion); // the snapshot cannot show the winner's version
		await transaction.DisposeAsync();
	}

	[Fact]
	public async Task Append_UnderASnapshot_RefusedByThePrimaryKey_RethrowsIt()
	{
		var race = new RaceSwitch();
		await using ServiceProvider provider = Build(race);
		Guid id = await StreamAtVersionZeroAsync(provider);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IDataTransaction transaction = await EventUnitOfWork(scope).BeginTransactionAsync(IsolationLevel.Serializable);

		race.Arm("2627"); // the event's KeyId collides: a duplicate event, not a lost race
		await Assert.ThrowsAsync<SqlServerLikeException>(
			() => Events(scope).AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = 0 }));
		await transaction.DisposeAsync();
	}

	[Fact]
	public async Task Append_OutsideASnapshot_TrustsTheReRead()
	{
		var race = new RaceSwitch();
		await using ServiceProvider provider = Build(race);
		Guid id = await StreamAtVersionZeroAsync(provider);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		// The re-read would see a winner; it sees none, so the error is not a lost race.
		race.Arm("2601");
		await Assert.ThrowsAsync<SqlServerLikeException>(
			() => Events(scope).AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = 0 }));
	}

	[Fact]
	public async Task Append_WhenTheDatabaseRolledTheTransactionBack_ThrowsTheConcurrencyException()
	{
		var race = new RaceSwitch();
		await using ServiceProvider provider = Build(race);
		Guid id = await StreamAtVersionZeroAsync(provider);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IDataTransaction transaction = await EventUnitOfWork(scope).BeginTransactionAsync(IsolationLevel.Serializable);

		// SQL Server rolls the whole transaction back on a snapshot conflict: the savepoint cannot be rolled back.
		race.Arm("3960", abortTransaction: true);
		EventStreamConcurrencyException conflict = await Assert.ThrowsAsync<EventStreamConcurrencyException>(
			() => Events(scope).AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = 0 }));

		Assert.Null(conflict.ActualVersion);
		await DisposeAbortedAsync(transaction);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task InboxReceive_UnderASnapshot_RefusedByThePrimaryKey_ReportsProcessing(bool abortTransaction)
	{
		var race = new RaceSwitch();
		await using ServiceProvider provider = Build(race);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IDataTransaction transaction = await EventUnitOfWork(scope).BeginTransactionAsync(IsolationLevel.Serializable);

		race.Arm("2627", abortTransaction);
		InboxReceiveResult result = await scope.ServiceProvider.GetRequiredService<IInboxStore>()
			.ReceiveAsync(new SqliteShipped { Reference = "race" }, "billing");

		Assert.Equal(EventStatus.PROCESSING, result.Status);
		Assert.Null(result.RetryAfter); // the winner cannot be read
		await DisposeAbortedAsync(transaction);
	}

	[Theory] // the winner already settled the event: its state is reported, as a receive that reads the row reports it
	[InlineData(nameof(EventStatus.PROCESSED), EventStatus.DUPLICATE, false)]
	[InlineData(nameof(EventStatus.SUSPENDED), EventStatus.SUSPENDED, false)]
	[InlineData(nameof(EventStatus.ONERROR), EventStatus.ONERROR, true)]
	[InlineData("ARCHIVED", EventStatus.DUPLICATE, false)] // an unknown status is treated as processed
	public async Task InboxReceive_LosingToASettledWinner_ReportsItsState(string winnerStatus, EventStatus expected, bool retryAfter)
	{
		var race = new RaceSwitch();
		await using ServiceProvider provider = Build(race);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		race.Arm("2627", winner: entity =>
		{
			var row = (DataEventInbox)entity;
			row.SetStatus(winnerStatus, DateTime.UtcNow);
			row.NextAttemptOn = DateTime.UtcNow.AddHours(1);
		});
		InboxReceiveResult result = await scope.ServiceProvider.GetRequiredService<IInboxStore>()
			.ReceiveAsync(new SqliteShipped { Reference = "race" }, "billing");

		Assert.Equal(expected, result.Status);
		Assert.Equal(retryAfter, result.RetryAfter is not null);
	}

	private ServiceProvider Build(RaceSwitch race) =>
		_database.CreateProvider(configure: services =>
		{
			services.AddSingleton(race);
			ServiceDescriptor unitOfWork = services.Last(d => d.ServiceType == typeof(IDataUnitOfWork) && !d.IsKeyedService);
			services.AddXEventUnitOfWork(sp => new RacingUnitOfWork(
				(IDataUnitOfWork)unitOfWork.ImplementationFactory!(sp),
				sp.GetRequiredService<IDataSqlServiceAccessor>(),
				race));
		});

	private static async Task<Guid> StreamAtVersionZeroAsync(ServiceProvider provider)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		Guid id = Guid.CreateVersion7();
		await Events(scope).AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = -1 });
		return id;
	}

	private static IEventStore Events(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IEventStore>();

	private static IDataUnitOfWork EventUnitOfWork(AsyncServiceScope scope) =>
		scope.ServiceProvider.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork);

	// A transaction the simulated server already rolled back: SQLite refuses to roll it back again.
	private static async Task DisposeAbortedAsync(IDataTransaction transaction)
	{
		try
		{
			await transaction.DisposeAsync();
		}
		catch (SqliteException)
		{
		}
	}

	private static SqliteDeposited Deposit(Guid id) => new() { StreamId = id, Amount = 1m };

	private sealed class RaceSwitch
	{
		private string? _errorNumber;
		private bool _abortTransaction;
		private Action<object>? _winner;

		// winner: the refused rows are first written by a concurrent receiver, changed by this action. They are written on
		// the loser's connection, so outside a transaction only: a savepoint rollback would take them back.
		public void Arm(string errorNumber, bool abortTransaction = false, Action<object>? winner = null) =>
			(_errorNumber, _abortTransaction, _winner) = (errorNumber, abortTransaction, winner);

		public (string Number, bool Abort, Action<object>? Winner)? Take()
		{
			if (_errorNumber is not { } number)
			{
				return null;
			}

			_errorNumber = null;
			return (number, _abortTransaction, _winner);
		}
	}

	/// <summary>The exception SqlClient throws, as the stores see it: a <see cref="DbException"/> with no
	/// <c>SqlState</c>, its error number in <c>Data</c>.</summary>
	private sealed class SqlServerLikeException : DbException
	{
		public SqlServerLikeException(string errorNumber)
			: base($"SQL Server error {errorNumber}.")
		{
			Data["HelpLink.ProdName"] = "Microsoft SQL Server";
			Data["HelpLink.EvtSrc"] = "MSSQLServer";
			Data["HelpLink.EvtID"] = errorNumber;
		}
	}

	/// <summary>Refuses the next insert, once, with the armed error; can roll the transaction back first, as SQL Server
	/// does on a snapshot conflict.</summary>
	private sealed class RacingRepository<TEntity>(IDataConnectionScope scope, IDataSqlServiceAccessor accessor, RaceSwitch race)
		: DataRepository<TEntity>(scope, accessor)
		where TEntity : class
	{
		public override async Task<int> InsertAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)
		{
			if (race.Take() is not { } armed)
			{
				return await base.InsertAsync(entities, cancellationToken);
			}

			if (armed.Winner is { } winner)
			{
				TEntity[] rows = [.. entities];
				foreach (TEntity row in rows)
				{
					winner(row);
				}

				_ = await base.InsertAsync(rows, cancellationToken);
			}

			if (armed.Abort)
			{
				DbCommand rollback = ConnectionScope.CreateCommand();
				await using (rollback)
				{
					rollback.CommandText = "ROLLBACK";
					_ = await rollback.ExecuteNonQueryAsync(cancellationToken);
				}
			}

			throw new SqlServerLikeException(armed.Number);
		}
	}

	private sealed class RacingUnitOfWork(IDataUnitOfWork inner, IDataSqlServiceAccessor accessor, RaceSwitch race) : IDataUnitOfWork
	{
		public IDataConnectionScope ConnectionScope => inner.ConnectionScope;

		public IDataTransaction? CurrentTransaction => inner.CurrentTransaction;

		public bool HasActiveTransaction => inner.HasActiveTransaction;

		public IDataRepository<TEntity> GetRepository<TEntity>()
			where TEntity : class =>
			typeof(TEntity) == typeof(DataEventDomain) || typeof(TEntity) == typeof(DataEventInbox)
				? new RacingRepository<TEntity>(inner.ConnectionScope, accessor, race)
				: inner.GetRepository<TEntity>();

		public Task<IDataTransaction> BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.Unspecified, CancellationToken cancellationToken = default) =>
			inner.BeginTransactionAsync(isolationLevel, cancellationToken);

		public IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.Unspecified) => inner.BeginTransaction(isolationLevel);

		public void Dispose() => inner.Dispose();

		public ValueTask DisposeAsync() => inner.DisposeAsync();
	}
}
