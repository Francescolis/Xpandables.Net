using System.Events.IntegrationEvents;

using BenchmarkDotNet.Attributes;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Benchmarks;

/// <summary>
/// The outbox cycle on SQLite in memory: <see cref="Events"/> integration events enqueued, then one scheduler run that
/// claims, publishes and completes them; and one inbox receive and completion. Each against the minimal ADO.NET work.
/// </summary>
[MemoryDiagnoser]
public class IntegrationCycleBenchmarks
{
	private readonly NoopConsumer _consumer = new();
	private BenchDatabase _database = null!;
	private ServiceProvider _provider = null!;
	private IScheduler _scheduler = null!;
	private ServiceProvider _sequentialProvider = null!;
	private IScheduler _sequentialScheduler = null!;

	[Params(10, 100)]
	public int Events { get; set; }

	[GlobalSetup]
	public async Task SetupAsync()
	{
		_database = new BenchDatabase();
		_provider = _database.CreateProvider(services =>
		{
			services.AddXEventConsumer<OrderShipped, NoopConsumer>(factory: null);
			services.AddXScheduler();
		});
		_scheduler = _provider.GetRequiredService<IScheduler>();
		_sequentialProvider = _database.CreateProvider(services =>
		{
			services.AddXEventConsumer<OrderShipped, NoopConsumer>(factory: null);
			services.AddXScheduler();
			services.Configure<SchedulerOptions>(options => options.MaxConcurrentProcessors = 1);
		});
		_sequentialScheduler = _sequentialProvider.GetRequiredService<IScheduler>();

		await RawOutboxCycleAsync().ConfigureAwait(false);
		await OutboxCycleAsync().ConfigureAwait(false);
		await RawInboxAsync().ConfigureAwait(false);
		await InboxAsync().ConfigureAwait(false);
		Console.WriteLine($"// commands for {Events} outbox event(s): {await _database.Commands.CountAsync(OutboxCycleAsync).ConfigureAwait(false)} (raw: 3); " +
			$"inbox receive and complete: {await _database.Commands.CountAsync(InboxAsync).ConfigureAwait(false)} (raw: 2)");
	}

	[GlobalCleanup]
	public async Task CleanupAsync()
	{
		await _provider.DisposeAsync().ConfigureAwait(false);
		await _sequentialProvider.DisposeAsync().ConfigureAwait(false);
		_database.Dispose();
	}

	[Benchmark(Baseline = true)]
	public async Task RawOutboxCycleAsync()
	{
		await using SqliteConnection connection = _database.Open();
		await RawSql.OutboxCycleAsync(connection, NewEvents(), _consumer).ConfigureAwait(false);
	}

	[Benchmark]
	public async Task OutboxCycleAsync()
	{
		await using (AsyncServiceScope scope = _provider.CreateAsyncScope())
		{
			await scope.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync(NewEvents()).ConfigureAwait(false);
		}

		await _scheduler.ScheduleAsync().ConfigureAwait(false);
	}

	/// <summary>The same cycle with one event published at a time: no concurrent writes to the in-memory database.</summary>
	[Benchmark]
	public async Task OutboxCycleSequentialAsync()
	{
		await using (AsyncServiceScope scope = _sequentialProvider.CreateAsyncScope())
		{
			await scope.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync(NewEvents()).ConfigureAwait(false);
		}

		await _sequentialScheduler.ScheduleAsync().ConfigureAwait(false);
	}

	[Benchmark]
	public async Task RawInboxAsync()
	{
		await using SqliteConnection connection = _database.Open();
		await RawSql.InboxAsync(connection, new OrderShipped()).ConfigureAwait(false);
	}

	[Benchmark]
	public async Task InboxAsync()
	{
		var shipped = new OrderShipped();
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		IInboxStore inbox = scope.ServiceProvider.GetRequiredService<IInboxStore>();
		_ = await inbox.ReceiveAsync(shipped, "billing").ConfigureAwait(false);
		await inbox.CompleteAsync(CancellationToken.None, new CompletedInboxEvent(shipped.EventId, "billing")).ConfigureAwait(false);
	}

	private OrderShipped[] NewEvents()
	{
		var events = new OrderShipped[Events];
		for (int i = 0; i < events.Length; i++)
		{
			events[i] = new OrderShipped();
		}

		return events;
	}
}
