using System.Data;
using System.Data.Common;
using System.Events.Data;
using System.Events.DomainEvents;
using System.Events.Tests.Support;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>
/// Deferred minor E2b-4 (owner: detect the SQL Server errors). Under SQL Server SNAPSHOT isolation the re-read after a
/// refused insert sees the transaction's snapshot, not the winner, and SqlClient sets no <c>SqlState</c>: the error
/// number SqlClient puts in <c>Exception.Data["HelpLink.EvtID"]</c> says the version moved. The provider's exception is
/// simulated over SQLite, with the same <c>Data</c> entries SqlClient writes.
/// </summary>
public sealed class EventStoreSqlServerRaceTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Theory]
	[InlineData("2601")] // duplicate key in a unique index: the insert lost the race
	[InlineData("2627")] // unique constraint violation
	[InlineData("3960")] // snapshot isolation update conflict
	public async Task Append_RefusedWithASqlServerConflict_ThrowsTheConcurrencyException(string errorNumber)
	{
		var race = new RaceSwitch();
		await using ServiceProvider provider = Build(race);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore events = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid id = Guid.CreateVersion7();
		await events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = -1 });

		race.ErrorNumber = errorNumber;
		EventStreamConcurrencyException thrown = await Assert.ThrowsAsync<EventStreamConcurrencyException>(
			() => events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = 0 }));

		Assert.IsType<SqlServerLikeException>(thrown.InnerException);
	}

	[Fact]
	public async Task Append_RefusedWithAnotherSqlServerError_RethrowsIt()
	{
		var race = new RaceSwitch();
		await using ServiceProvider provider = Build(race);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore events = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid id = Guid.CreateVersion7();
		await events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = -1 });

		race.ErrorNumber = "547"; // a foreign-key violation says nothing about the version
		await Assert.ThrowsAsync<SqlServerLikeException>(
			() => events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = 0 }));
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

	private static SqliteDeposited Deposit(Guid id) => new() { StreamId = id, Amount = 1m };

	private sealed class RaceSwitch
	{
		public string? ErrorNumber { get; set; }
	}

	/// <summary>The exception SqlClient throws, as the event store sees it: a <see cref="DbException"/> with no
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

	/// <summary>Refuses the next domain-event insert, once, with the armed error.</summary>
	private sealed class RacingRepository(IDataConnectionScope scope, IDataSqlServiceAccessor accessor, RaceSwitch race)
		: DataRepository<DataEventDomain>(scope, accessor)
	{
		public override Task<int> InsertAsync(IEnumerable<DataEventDomain> entities, CancellationToken cancellationToken = default)
		{
			if (race.ErrorNumber is not { } number)
			{
				return base.InsertAsync(entities, cancellationToken);
			}

			race.ErrorNumber = null;
			return Task.FromException<int>(new SqlServerLikeException(number));
		}
	}

	private sealed class RacingUnitOfWork(IDataUnitOfWork inner, IDataSqlServiceAccessor accessor, RaceSwitch race) : IDataUnitOfWork
	{
		public IDataConnectionScope ConnectionScope => inner.ConnectionScope;

		public IDataTransaction? CurrentTransaction => inner.CurrentTransaction;

		public bool HasActiveTransaction => inner.HasActiveTransaction;

		public IDataRepository<TEntity> GetRepository<TEntity>()
			where TEntity : class =>
			typeof(TEntity) == typeof(DataEventDomain)
				? (IDataRepository<TEntity>)(object)new RacingRepository(inner.ConnectionScope, accessor, race)
				: inner.GetRepository<TEntity>();

		public Task<IDataTransaction> BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.Unspecified, CancellationToken cancellationToken = default) =>
			inner.BeginTransactionAsync(isolationLevel, cancellationToken);

		public IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.Unspecified) => inner.BeginTransaction(isolationLevel);

		public void Dispose() => inner.Dispose();

		public ValueTask DisposeAsync() => inner.DisposeAsync();
	}
}
