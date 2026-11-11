using System.Data;
using System.Events.Data;
using System.Events.IntegrationEvents;
using System.Text.Json;

using BenchmarkDotNet.Attributes;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Benchmarks;

/// <summary>
/// The parts of an append, timed one by one: creating an event, converting ten events to entities, and inserting ten
/// entities through the repository (with their conversion) on SQLite in memory.
/// </summary>
[MemoryDiagnoser]
public class AnatomyBenchmarks
{
	private readonly Guid _id = Guid.CreateVersion7();
	private readonly EventConverterDomain _converter = new(new EventSerializer(
		new EventTypeRegistry([new EventTypeInfo(typeof(Deposited), nameof(Deposited), 1, [])]),
		new DefaultJsonSerializerContext(new JsonSerializerOptions { TypeInfoResolver = BenchEventsJsonContext.Default }),
		[]));
	private BenchDatabase _database = null!;
	private ServiceProvider _provider = null!;
	private DataCommandContext _statement;

	[GlobalSetup]
	public async Task SetupAsync()
	{
		_database = new BenchDatabase();
		_provider = _database.CreateProvider();
		_ = await InsertTenEntitiesThroughTheRepository().ConfigureAwait(false);
		_statement = _database.Commands.Last;
		await EnqueueTenOutboxEvents().ConfigureAwait(false);
		Console.WriteLine($"// enqueue of ten events: {_database.Commands.Last.Parameters.Count} parameters: {_database.Commands.Last.CommandText[..200]}");
		Console.WriteLine($"// insert of ten entities: {_statement.Parameters.Count} parameters, {_statement.CommandText.Length} characters: {_statement.CommandText}");
	}

	[GlobalCleanup]
	public async Task CleanupAsync()
	{
		await _provider.DisposeAsync().ConfigureAwait(false);
		_database.Dispose();
	}

	[Benchmark]
	public Deposited CreateEvent() => new() { StreamId = _id, Amount = 1m };

	[Benchmark]
	public int ConvertTenEventsToEntities()
	{
		int length = 0;
		for (int i = 0; i < 10; i++)
		{
			length += _converter.ConvertEventToData(new Deposited { StreamId = _id, StreamVersion = i, Amount = 1m }).EventData.Length;
		}

		return length;
	}

	[Benchmark]
	public async Task<int> InsertTenEntitiesThroughTheRepository()
	{
		Guid id = Guid.CreateVersion7();
		var entities = new DataEventDomain[10];
		for (int i = 0; i < entities.Length; i++)
		{
			entities[i] = _converter.ConvertEventToData(new Deposited { StreamId = id, StreamVersion = i, Amount = 1m });
		}

		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork);
		return await unitOfWork.GetRepository<DataEventDomain>().InsertAsync(entities).ConfigureAwait(false);
	}

	/// <summary>The statement the repository sends for ten entities, bound by its own binder, sent on a raw connection.</summary>
	[Benchmark]
	public async Task<int> SendTheRepositoryStatementRaw()
	{
		var fresh = new Dictionary<Guid, Guid>();
		var parameters = new SqlParameter[_statement.Parameters.Count];
		for (int i = 0; i < parameters.Length; i++)
		{
			SqlParameter parameter = _statement.Parameters[i];
			parameters[i] = parameter.Value is Guid key
				? parameter with { Value = fresh.TryGetValue(key, out Guid value) ? value : fresh[key] = Guid.CreateVersion7() }
				: parameter;
		}

		await using SqliteConnection connection = _database.Open();
		await using SqliteCommand command = connection.CreateCommand();
		command.CommandText = _statement.CommandText;
		new SqlQueryResult(_statement.CommandText, parameters).ApplyParameters(command, SqlDialect.SQLite);
		return await command.ExecuteNonQueryAsync().ConfigureAwait(false);
	}

	/// <summary>What the scheduler does around each event besides publishing it: a scope, its services, one completion.</summary>
	[Benchmark]
	public async Task CompleteOneOutboxEventInItsScope()
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		_ = scope.ServiceProvider.GetRequiredService<IEventPublisher>();
		await scope.ServiceProvider.GetRequiredService<IOutboxStore>()
			.CompleteAsync([new CompletedOutboxEvent(Guid.CreateVersion7()) { ClaimId = Guid.CreateVersion7() }], CancellationToken.None)
			.ConfigureAwait(false);
	}

	/// <summary>A scope and its services alone.</summary>
	[Benchmark]
	public async Task ScopeAndServicesAlone()
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		_ = scope.ServiceProvider.GetRequiredService<IEventPublisher>();
		_ = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
	}

	/// <summary>Ten integration events written to the outbox.</summary>
	[Benchmark]
	public async Task EnqueueTenOutboxEvents()
	{
		var events = new OrderShipped[10];
		for (int i = 0; i < events.Length; i++)
		{
			events[i] = new OrderShipped();
		}

		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync(events).ConfigureAwait(false);
	}

	/// <summary>Ten integration events written to the outbox, then claimed (the scheduler's first step).</summary>
	[Benchmark]
	public async Task<int> EnqueueAndClaimTenOutboxEvents()
	{
		await EnqueueTenOutboxEvents().ConfigureAwait(false);
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		OutboxClaim claim = await scope.ServiceProvider.GetRequiredService<IOutboxStore>()
			.ClaimAsync(10, TimeSpan.FromMinutes(5), 5).ConfigureAwait(false);
		await scope.ServiceProvider.GetRequiredService<IOutboxStore>()
			.CompleteAsync([.. claim.Events.Select(e => new CompletedOutboxEvent(e.EventId) { ClaimId = claim.ClaimId })], CancellationToken.None)
			.ConfigureAwait(false);
		return claim.Events.Count;
	}
}
