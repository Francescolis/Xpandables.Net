using System.Events.Domain;
using System.Events.DomainEvents;

using BenchmarkDotNet.Attributes;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Benchmarks;

/// <summary>
/// Reading a stream of <see cref="Events"/> events on SQLite in memory: the minimal ADO.NET work, the event store, and
/// the aggregate store (read and replay).
/// </summary>
[MemoryDiagnoser]
public class StoreReadBenchmarks
{
	private readonly Guid _libraryStream = Guid.CreateVersion7();
	private readonly Guid _rawStream = Guid.CreateVersion7();
	private BenchDatabase _database = null!;
	private ServiceProvider _provider = null!;

	[Params(10, 100)]
	public int Events { get; set; }

	[GlobalSetup]
	public async Task SetupAsync()
	{
		_database = new BenchDatabase();
		_provider = _database.CreateProvider();

		var account = new Account();
		for (int i = 0; i < Events; i++)
		{
			account.Deposit(_libraryStream, 1m);
		}

		await using (AsyncServiceScope scope = _provider.CreateAsyncScope())
		{
			_ = await scope.ServiceProvider.GetRequiredService<IAggregateStore<Account>>().AppendAsync(account).ConfigureAwait(false);
		}

		await using (SqliteConnection connection = _database.Open())
		{
			await RawSql.AppendAsync(connection, _rawStream,
				[.. Enumerable.Range(0, Events).Select(i => new Deposited { StreamId = _rawStream, StreamVersion = i, Amount = 1m })]).ConfigureAwait(false);
		}

		decimal raw = await RawReadAsync().ConfigureAwait(false);
		decimal events = await EventStoreReadAsync().ConfigureAwait(false);
		decimal aggregate = await AggregateStoreReadAsync().ConfigureAwait(false);
		Console.WriteLine($"// read {Events} event(s): raw {raw}, event store {events}, aggregate store {aggregate}; commands: event store " +
			$"{await _database.Commands.CountAsync(EventStoreReadAsync).ConfigureAwait(false)}, aggregate store " +
			$"{await _database.Commands.CountAsync(AggregateStoreReadAsync).ConfigureAwait(false)} (raw: 1)");
	}

	[GlobalCleanup]
	public async Task CleanupAsync()
	{
		await _provider.DisposeAsync().ConfigureAwait(false);
		_database.Dispose();
	}

	[Benchmark(Baseline = true)]
	public async Task<decimal> RawReadAsync()
	{
		await using SqliteConnection connection = _database.Open();
		return await RawSql.ReadAsync(connection, _rawStream).ConfigureAwait(false);
	}

	[Benchmark]
	public async Task<decimal> EventStoreReadAsync()
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		decimal total = 0;
		await foreach (EnvelopeResult envelope in scope.ServiceProvider.GetRequiredService<IEventStore>()
			.ReadStreamAsync(new ReadStreamRequest { StreamId = _libraryStream, FromVersion = 0, MaxCount = int.MaxValue })
			.ConfigureAwait(false))
		{
			total += ((Deposited)envelope.Event).Amount;
		}

		return total;
	}

	[Benchmark]
	public async Task<decimal> AggregateStoreReadAsync()
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		Account account = await scope.ServiceProvider.GetRequiredService<IAggregateStore<Account>>().ReadAsync(_libraryStream).ConfigureAwait(false);
		return account.Balance;
	}
}
