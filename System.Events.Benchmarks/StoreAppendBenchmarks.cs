using System.Events.Domain;
using System.Events.DomainEvents;

using BenchmarkDotNet.Attributes;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Benchmarks;

/// <summary>
/// Appending <see cref="Events"/> events to a new stream on SQLite in memory: the minimal ADO.NET work, the event store,
/// and the aggregate store (scope, enrichment, publishing of the domain events, transaction).
/// </summary>
[MemoryDiagnoser]
public class StoreAppendBenchmarks
{
	private BenchDatabase _database = null!;
	private ServiceProvider _provider = null!;

	[Params(1, 10)]
	public int Events { get; set; }

	[GlobalSetup]
	public async Task SetupAsync()
	{
		_database = new BenchDatabase();
		_provider = _database.CreateProvider();
		await RawAppendAsync().ConfigureAwait(false);
		await EventStoreAppendAsync().ConfigureAwait(false);
		await AggregateStoreAppendAsync().ConfigureAwait(false);

		Console.WriteLine($"// commands for {Events} event(s): event store {await _database.Commands.CountAsync(EventStoreAppendAsync).ConfigureAwait(false)}, " +
			$"aggregate store {await _database.Commands.CountAsync(AggregateStoreAppendAsync).ConfigureAwait(false)} (raw: 2; savepoints not counted)");
	}

	[GlobalCleanup]
	public async Task CleanupAsync()
	{
		await _provider.DisposeAsync().ConfigureAwait(false);
		_database.Dispose();
	}

	[Benchmark(Baseline = true)]
	public async Task RawAppendAsync()
	{
		Guid id = Guid.CreateVersion7();
		await using SqliteConnection connection = _database.Open();
		await RawSql.AppendAsync(connection, id, NewEvents(id)).ConfigureAwait(false);
	}

	[Benchmark]
	public async Task EventStoreAppendAsync()
	{
		Guid id = Guid.CreateVersion7();
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		_ = await scope.ServiceProvider.GetRequiredService<IEventStore>()
			.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = NewEvents(id) }).ConfigureAwait(false);
	}

	[Benchmark]
	public async Task AggregateStoreAppendAsync()
	{
		Guid id = Guid.CreateVersion7();
		var account = new Account();
		for (int i = 0; i < Events; i++)
		{
			account.Deposit(id, 1m);
		}

		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		_ = await scope.ServiceProvider.GetRequiredService<IAggregateStore<Account>>().AppendAsync(account).ConfigureAwait(false);
	}

	private Deposited[] NewEvents(Guid id)
	{
		var events = new Deposited[Events];
		for (int i = 0; i < events.Length; i++)
		{
			events[i] = new Deposited { StreamId = id, StreamVersion = i, StreamName = nameof(Account), Amount = 1m };
		}

		return events;
	}
}
