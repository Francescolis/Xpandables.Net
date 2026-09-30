# System.Events review E2c Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Finish the System.Events review: one events unit of work for every store and the aggregate's transaction, one registration path with no `[Obsolete]` members, lighter publish/conversion/replay hot paths, table layouts that do not scan or split pages, the E2b follow-ups and the remaining domain findings — with measured gains.

**Architecture:** A keyed scoped `IDataUnitOfWork` (`EventStoreServiceKeys.UnitOfWork`) is injected into the three stores and `AggregateStore` with `[FromKeyedServices]`; the factory registration overloads and the obsolete members are deleted. The publisher and registries cache what they dispatch to per runtime event type, invalidated by a version bump. The scheduler fails a run's events in one call and judges health on first attempts only. Scripts gain a snapshot index and SQL Server non-clustered GUID keys. A BenchmarkDotNet project records before/after numbers.

**Tech Stack:** .NET 10, C# latest, Xpandables.Data 10.1.0 over SQLite (Microsoft.Data.Sqlite 10.0.0) and, in integration tests, SQL Server 2022 and PostgreSQL 16 through Testcontainers 4.6.0; xUnit 2.9.3; Microsoft.Extensions.TimeProvider.Testing; BenchmarkDotNet 0.15.8.

**Spec:** `docs/superpowers/specs/2026-09-30-system-events-e2c-design.md`

## Global Constraints

- Version stays `10.1.0`; changes are documented in BREAKING-CHANGES `## 10.1.0`, CHANGELOG (`### Xpandables.Events — E2c`) and MIGRATION.
- Other libraries are never edited; their breakages and requests go to `docs/superpowers/pending-adjustments.md`.
- A member whose behavior cannot be kept is removed and documented, never `[Obsolete]`: System.Events carries no `[Obsolete]` member after E2c (E2c-5). The store factory overloads are removed (E2c-1).
- System.Events is `IsAotCompatible`; no reflection path; libraries build with 0 warnings.
- New optional dependencies are optional constructor parameters with a `null` default, as in E2b.
- Files keep UTF-8 BOM + CRLF: after a shell edit run `python $W/crlf.py <file>`; prefer Python edits with CRLF-aware load/save (see the E2b workspace scripts) or the Write/Edit tools. Repo C# is tab-indented.
- Tests run in the `mcr.microsoft.com/dotnet/sdk:10.0` container; integration tests also mount the Docker socket.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; nothing is pushed.

`$W` is `.superpowers/sdd/2026-09-30-system-events-e2c`.

## Review Focus

1. An application that registered `AddXEventStore()` etc. and **also** its own keyed/extra `IDataUnitOfWork` (multi-database): the stores must keep using the default database unless `AddXEventUnitOfWork(factory)` says otherwise — pinned by `EventsUnitOfWork_WithoutAFactory_IsTheScopesDefaultUnitOfWork` (Task 2).
2. Subscribing or unsubscribing while another thread publishes the same event type: a publish never throws and sees either the old or the new handler set, never a torn one — pinned by `ConcurrentSubscribeAndPublish_NeverThrows` (Task 4).
3. A scheduler run in which some first attempts fail and a parked retry also fails: only the first attempts decide the run; the parked one is counted once — pinned by `MixedRun_FirstAttemptsDecide_AndParkedCountsOnce` (Task 6).
4. Existing SQL Server databases after the cheap MIGRATION block only (no key rebuild): the stores keep working unchanged — pinned by `CheapMigrationBlock_LeavesTheStoresWorking` (Task 8).
5. `AggregateStateContext` subclasses whose `CanTransitionTo` rejects the *initial* state: construction still succeeds (the initial state is not a transition) — pinned by `InitialState_IsNotATransition` (Task 5).

---

### Task 0: Workspace and baseline

- [ ] **Step 1:** Create `$W`; copy `crlf.py`, `green.sh`, `integration.sh` from `.superpowers/sdd/2026-09-30-system-events-e2b/` replacing `2026-09-30-system-events-e2b` with `2026-09-30-system-events-e2c` in the scripts. Create `$W/bench.sh`:

```bash
#!/bin/bash
# usage: bench.sh <label> — runs System.Events.Benchmarks in the SDK container (short job) and keeps the reports.
cd /c/Users/Kamersoft/Software/Xpandables.Net
W=.superpowers/sdd/2026-09-30-system-events-e2c
MSYS_NO_PATHCONV=1 docker run --rm -v "C:/Users/Kamersoft/Software/Xpandables.Net:/src" -v xnet-nuget:/root/.nuget/packages -v xnet-artifacts:/artifacts -w /src mcr.microsoft.com/dotnet/sdk:10.0 bash -c "
dotnet run -c Release --project System.Events.Benchmarks/System.Events.Benchmarks.csproj --artifacts-path /artifacts -- --filter '*' --job short --memory --exporters markdown --artifacts /src/$W/bench-$1 > /src/$W/bench-$1.log 2>&1; rc=\$?
tail -40 /src/$W/bench-$1.log; exit \$rc
"
```

- [ ] **Step 2:** `bash $W/green.sh > $W/baseline.log 2>&1; tail -4 $W/baseline.log`. Expected: 0 warnings; Generators 164/164; Events 253/253. Ledger it.

---

### Task 1: Benchmarks project and the "before" numbers

**Files:** Create `System.Events.Benchmarks/System.Events.Benchmarks.csproj`, `Program.cs`, `PublishBenchmarks.cs`, `ReplayBenchmarks.cs`, `ConverterBenchmarks.cs`; modify `Xpandables.Net.slnx`; modify the spec (results table).

**Interfaces — Produces:** the benchmark classes `PublishBenchmarks` (`[Params(1, 5, 20)] Subscribers`), `ReplayBenchmarks`, `ConverterBenchmarks` (consumed by Task 9's "after" run).

- [ ] **Step 1: Project** — `System.Events.Benchmarks.csproj`, copied from `System.Data.Benchmarks.csproj` (same properties, `BenchmarkDotNet` 0.15.8, `Microsoft.CodeAnalysis.CSharp` 5.9.0 alignment), with `<ProjectReference Include="..\System.Events\System.Events.csproj" />` and the System.Generators analyzer reference. `Program.cs`: `BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);` (top-level, as System.Data.Benchmarks). Add it to `Xpandables.Net.slnx` next to System.Data.Benchmarks with the same `<Platform Solution="*|x64" Project="x64" />`.

- [ ] **Step 2: Benchmarks**

```csharp
// PublishBenchmarks.cs
using System.Events;

using BenchmarkDotNet.Attributes;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Benchmarks;

[MemoryDiagnoser]
public class PublishBenchmarks
{
	private EventPublisherSubscriber _publisher = null!;
	private ServiceProvider _provider = null!;
	private readonly BenchEvent _event = new();

	[Params(1, 5, 20)]
	public int Subscribers { get; set; }

	[GlobalSetup]
	public void Setup()
	{
		var services = new ServiceCollection();
		services.AddXEventConsumer<BenchEvent, BenchConsumer>(factory: null);
		_provider = services.BuildServiceProvider();
		_publisher = new EventPublisherSubscriber(new StaticEventConsumerRegistry(_provider));
		for (int i = 0; i < Subscribers; i++)
		{
			_publisher.Subscribe<BenchEvent>(static _ => { });
			_publisher.Subscribe<IEvent>(static _ => { });
		}
	}

	[GlobalCleanup]
	public void Cleanup()
	{
		_publisher.Dispose();
		_provider.Dispose();
	}

	[Benchmark]
	public Task Publish() => _publisher.PublishAsync(_event);
}

public sealed record BenchEvent : EventBase;

public sealed class BenchConsumer : IEventConsumer<BenchEvent>
{
	public Task ConsumeAsync(BenchEvent @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
}
```

(If the base record for a plain event is not `EventBase`, use the one System.Events.Tests uses for its publisher tests; a lambda subscribed twice is one subscription — use `for` with a fresh lambda per iteration by capturing `i`: `_publisher.Subscribe<BenchEvent>(_ => GC.KeepAlive(i))`.)

```csharp
// ReplayBenchmarks.cs — replays 1000 events into an aggregate (the SnapshotCounter shape of System.Events.Tests).
[MemoryDiagnoser]
public class ReplayBenchmarks
{
	private BenchCounted[] _history = [];

	[GlobalSetup]
	public void Setup()
	{
		Guid id = Guid.CreateVersion7();
		_history = [.. Enumerable.Range(0, 1000).Select(i => new BenchCounted { StreamId = id, StreamVersion = i })];
	}

	[Benchmark]
	public int Replay()
	{
		var counter = new BenchCounter();
		counter.LoadFromHistory(_history);
		return counter.Count;
	}
}

public sealed record BenchCounted : DomainEvent;

public sealed class BenchCounter : Aggregate
{
	public BenchCounter() => On<BenchCounted>(_ => Count++);

	public int Count { get; private set; }
}
```

```csharp
// ConverterBenchmarks.cs — domain converter round trip over a source-generated JSON context.
[MemoryDiagnoser]
public class ConverterBenchmarks
{
	private readonly EventConverterDomain _converter = new(
		new CacheTypeResolver(new Dictionary<string, Type> { [nameof(BenchDeposited)] = typeof(BenchDeposited) }),
		new DefaultJsonSerializerContext(new JsonSerializerOptions { TypeInfoResolver = BenchJsonContext.Default }));
	private readonly BenchDeposited _event = new() { StreamId = Guid.CreateVersion7(), Amount = 12.5m };

	[Benchmark]
	public IDomainEvent RoundTrip() => _converter.ConvertDataToEvent(_converter.ConvertEventToData(_event));
}

public sealed record BenchDeposited : DomainEvent
{
	public required decimal Amount { get; init; }
}

[JsonSerializable(typeof(BenchDeposited))]
internal sealed partial class BenchJsonContext : JsonSerializerContext;
```

(Add the `using` lines the compiler asks for: `System.Events.Data`, `System.Events.Domain`, `System.Events.DomainEvents`, `System.Text.Json`, `System.Text.Json.Serialization`.)

- [ ] **Step 3: Build and run "before".** `LIBS="System.Events.Benchmarks/System.Events.Benchmarks.csproj" TESTS="" bash $W/green.sh > $W/t1-build.log 2>&1; tail -3 $W/t1-build.log` → 0 warnings, 0 errors (a benchmark project warning that is not ours → fix in the project, never with a blanket `NoWarn`). Then `bash $W/bench.sh before`. Expected: three tables (Publish ×3 params, Replay, RoundTrip) with Mean and Allocated.

- [ ] **Step 4: Record.** Append to the spec a `## Results` section with a table `| Benchmark | Before mean | Before allocated | After mean | After allocated |`, one row per benchmark/param, the "after" columns `—`. Note the machine line BenchmarkDotNet prints.

- [ ] **Step 5: Commit** (`git add System.Events.Benchmarks Xpandables.Net.slnx docs/superpowers/specs`; "Benchmarks for System.Events and the E2c baseline" + trailer).

---

### Task 2: The events unit of work; registrations; obsolete members removed

**Files:** Create `System.Events/DependencyInjection/EventStoreServiceKeys.cs`. Modify `System.Events/DependencyInjection/IEventExtensions.cs`, `System.Events/Data/EventStore.cs`, `System.Events/Data/OutboxStore.cs`, `System.Events/Data/InboxStore.cs`, `System.Events/Domain/AggregateStore.cs`, `System.Events/IEventConsumerRegistry.cs`, `System.Events/DomainEvents/IEventSourcingExtensions.cs`. Tests: `System.Events.Tests/EventsUnitOfWorkTests.cs` (create), `System.Events.Tests/AggregateStoreSqliteTests.cs`, `System.Events.Tests/SubscriptionTests.cs`, `System.Events.Tests/EventConsumerRegistryTests.cs`, `System.Events.Tests/EventPublisherSubscriberTests.cs`.

**Interfaces — Produces:** `public static class EventStoreServiceKeys { public const string UnitOfWork = "Xpandables.Events.UnitOfWork"; }` (namespace `System.Events`); `IEventExtensions.AddXEventUnitOfWork(this IServiceCollection services, Func<IServiceProvider, IDataUnitOfWork>? factory = null)`; `AddXOutboxStore()`, `AddXInboxStore()`, `AddXAllEventStores()` parameterless.

- [ ] **Step 1: Failing tests** — `EventsUnitOfWorkTests.cs`:

```csharp
using System.Data;
using System.Events.Tests.Support;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

public sealed class EventsUnitOfWorkTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact]
	public async Task EventsUnitOfWork_WithoutAFactory_IsTheScopesDefaultUnitOfWork()
	{
		await using ServiceProvider provider = _database.CreateProvider(configure: services =>
			services.AddKeyedScoped<IDataUnitOfWork>("other", (sp, _) => throw new InvalidOperationException("not used")));
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		Assert.Same(
			scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>(),
			scope.ServiceProvider.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork));
	}

	[Fact]
	public async Task EventsUnitOfWork_WithAFactory_IsTheFactorysOncePerScope()
	{
		int created = 0;
		await using ServiceProvider provider = _database.CreateProvider(configure: services =>
		{
			ServiceDescriptor unitOfWork = services.Last(d => d.ServiceType == typeof(IDataUnitOfWork) && !d.IsKeyedService);
			services.AddXEventUnitOfWork(sp => { created++; return (IDataUnitOfWork)unitOfWork.ImplementationFactory!(sp); });
		});
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		IDataUnitOfWork events = scope.ServiceProvider.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork);
		_ = scope.ServiceProvider.GetRequiredService<IEventStore>();
		_ = scope.ServiceProvider.GetRequiredService<IOutboxStore>();

		Assert.NotSame(scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>(), events);
		Assert.Equal(1, created);
	}

	[Fact]
	public void SystemEvents_HasNoObsoleteMember()
	{
		const BindingFlags members = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
		string[] obsolete = [.. typeof(IEvent).Assembly.GetExportedTypes()
			.SelectMany(type => type.GetMembers(members).Cast<MemberInfo>().Prepend(type))
			.Where(member => member.IsDefined(typeof(ObsoleteAttribute), inherit: false))
			.Select(member => $"{member.DeclaringType?.Name ?? ((Type)member).Name}.{member.Name}")];

		Assert.Empty(obsolete);
	}

	[Fact]
	public async Task SameConsumerRegisteredTwice_RunsOnce()
	{
		var calls = new CallCounter();
		await using ServiceProvider provider = _database.CreateProvider(configure: services =>
		{
			services.AddSingleton(calls);
			services.AddXEventPublisher();
			services.AddXEventConsumer<SqliteShipped, CountingShippedConsumer>(factory: null);
			services.AddXEventConsumer<SqliteShipped, CountingShippedConsumer>(factory: null);
		});

		await provider.GetRequiredService<IEventPublisher>().PublishAsync(new SqliteShipped { Reference = "twice" });

		Assert.Equal(1, calls.Count);
	}

	public sealed class CallCounter
	{
		public int Count;
	}

	public sealed class CountingShippedConsumer(CallCounter calls) : IEventConsumer<SqliteShipped>
	{
		public Task ConsumeAsync(SqliteShipped @event, CancellationToken cancellationToken = default)
		{
			Interlocked.Increment(ref calls.Count);
			return Task.CompletedTask;
		}
	}
}
```

(`using System.Reflection;` for the obsolete scan — reflection in tests only.) In `AggregateStoreSqliteTests.cs` add an `Action<IServiceCollection>? extra = null` last parameter to `Build`, invoked at the end of its `configure`, and:

```csharp
	[Fact]
	public async Task Append_UnderAFactoryUnitOfWork_RollsBackTheEventsWithTheTransaction()
	{
		var failures = new FailureSwitch(1);
		await using ServiceProvider provider = Build(failures, extra: services =>
		{
			// A unit of work of its own (another connection), as a keyed database would give.
			ServiceDescriptor unitOfWork = services.Last(d => d.ServiceType == typeof(IDataUnitOfWork) && !d.IsKeyedService);
			services.AddXEventUnitOfWork(sp => (IDataUnitOfWork)unitOfWork.ImplementationFactory!(sp));
		});
		Guid id = Guid.CreateVersion7();
		var counter = new SnapshotCounter();
		counter.Increment(id);

		await using (Session session = new(provider))
		{
			session.Pending.Add(new InboxProbeEvent());
			await Assert.ThrowsAsync<InvalidOperationException>(() => session.Store.AppendAsync(counter));
		}

		await using Session reader = new(provider);
		Assert.False(await reader.Events.StreamExistsAsync(id));
		Assert.Empty(await DequeueAsync(provider));
	}
```

In `SubscriptionTests.Subscription_UsesTheUnitOfWorkTheStoreWasRegisteredWith`, replace `services.AddXEventStore(sp => sp.GetRequiredKeyedService<IDataUnitOfWork>("events"));` with `services.AddXEventUnitOfWork(sp => sp.GetRequiredKeyedService<IDataUnitOfWork>("events"));` (the store now resolves the keyed events unit of work). Delete the tests of `EventConsumerRegistry` in `EventConsumerRegistryTests.cs` (the three using `new EventConsumerRegistry(provider)`) and any test calling `AddXEventSubscriber(ServiceLifetime…)` in `EventPublisherSubscriberTests.cs` (keep an equivalent assertion on `AddXEventSubscriber()` if the test checks sharing).

- [ ] **Step 2: Run RED.** `bash $W/green.sh "FullyQualifiedName~EventsUnitOfWorkTests|FullyQualifiedName~AggregateStoreSqliteTests|FullyQualifiedName~SubscriptionTests" > $W/t2-red.log 2>&1; tail -20 $W/t2-red.log`. Expected: compile errors (`EventStoreServiceKeys`, `AddXEventUnitOfWork`). Ledger it.

- [ ] **Step 3: Implement.**
  - `EventStoreServiceKeys.cs` (license header, namespace `System.Events`, XML docs: "The key of the keyed scoped `IDataUnitOfWork` the event stores and `AggregateStore` share: one transaction covers an aggregate's events, snapshot and outbox rows.").
  - `IEventExtensions`:

```csharp
	/// <summary>
	/// Registers the events unit of work (<see cref="EventStoreServiceKeys.UnitOfWork"/>), shared by the event, outbox and
	/// inbox stores and by <c>AggregateStore</c>, so that an append and its outbox rows are written in one transaction.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <param name="factory">Creates the unit of work once per scope (for instance a keyed database's); when
	/// <see langword="null"/>, the scope's default <see cref="IDataUnitOfWork"/> is used. A factory replaces an earlier
	/// registration; without one, an existing registration is kept.</param>
	/// <returns>The service collection.</returns>
	public static IServiceCollection AddXEventUnitOfWork(
		this IServiceCollection services,
		Func<IServiceProvider, IDataUnitOfWork>? factory = null)
	{
		ArgumentNullException.ThrowIfNull(services);

		if (factory is null)
		{
			services.TryAddKeyedScoped<IDataUnitOfWork>(
				EventStoreServiceKeys.UnitOfWork,
				static (provider, _) => provider.GetRequiredService<IDataUnitOfWork>());
			return services;
		}

		services.RemoveAllKeyed<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork);
		services.AddKeyedScoped<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork, (provider, _) => factory(provider));
		return services;
	}
```

    `AddXEventStore<TEventStore>()`, `AddXOutboxStore<TOutboxStore>()`, `AddXInboxStore<TInboxStore>()`, `AddXAggregateStore<TAggregate>()` and `AddXAggregateStore(Type)` call `services.AddXEventUnitOfWork();` first. Delete: `AddXEventStore(Func<…>? factory)`, `AddXEventStore<TDataEventDomain, TDataEventSnapshot>(factory)`, `AddXOutboxStore<TDataEventOutbox>(factory)`, `AddXInboxStore<TDataEventInbox>(factory)`; change `AddXOutboxStore(this IServiceCollection services, Func<…>? factory = null)` to `AddXOutboxStore(this IServiceCollection services) => services.AddXOutboxStore<OutboxStore<DataEventOutbox>>();` (same for inbox) and `AddXAllEventStores(this IServiceCollection services)` (no factory). Delete the `[Obsolete]` `AddXEventSubscriber(this IServiceCollection services, ServiceLifetime lifetime)`. `AddXEventConsumer` without a factory: `services.TryAddEnumerable(ServiceDescriptor.Transient<IEventConsumer<TEvent>, TEventConsumer>());`; `AddXInboxEventConsumer`: `services.TryAddEnumerable(ServiceDescriptor.Transient<IEventConsumer<TEvent>, InboxEventConsumerBehavior<TEvent, TEventConsumer>>());`. Delete `WithFactory` and `GetInstance` if nothing references them after the removal (grep).
  - Constructors: in `EventStore`, `OutboxStore`, `InboxStore`, and the `AggregateStore` primary constructor, annotate the unit-of-work parameter `[FromKeyedServices(EventStoreServiceKeys.UnitOfWork)] IDataUnitOfWork unitOfWork` (`using Microsoft.Extensions.DependencyInjection;`); add a `<remarks>` line to each class doc: "Resolved from DI, it takes the events unit of work (`EventStoreServiceKeys.UnitOfWork`)."
  - Delete `EventConsumerRegistry` (the `[Obsolete]` class) from `IEventConsumerRegistry.cs`. Delete the `DequeueUncommittedEvents` member of the `IEventSourcingExtensions` extension block (keep `Replay`).
  - Check: `grep -rn "Obsolete" System.Events --include=*.cs` → nothing.

- [ ] **Step 4: Run GREEN** (Step 2 command, then the whole suite): 0 warnings, all pass. If `[FromKeyedServices]` on a primary-constructor parameter is not honoured by `ActivatorUtilities` somewhere (a test failing with "Unable to resolve service for type IDataUnitOfWork" under a keyed-only setup), ledger it and resolve by registering the store with an explicit keyed-aware factory lambda in that one registration.

- [ ] **Step 5: Commit** ("One events unit of work for the stores and AggregateStore; factory and obsolete registrations removed (System.Events E2c)" + trailer).

---

### Task 3: Converters share one payload helper

**Files:** Create `System.Events/Data/JsonEventPayload.cs`; modify `EventConverterDomain.cs`, `EventConverterOutbox.cs`, `EventConverterSnapshot.cs`. Test: `System.Events.Tests/ConverterTests.cs` (create).

**Interfaces — Produces:** `internal sealed class JsonEventPayload(ICacheTypeResolver typeResolver, IJsonSerializerContext context)` with `string Write(object value, Type type)`, `object Read(string eventName, string data, bool required = true)` (resolves the type by name; `required: false` → `TryResolve` and `InvalidOperationException` with the caller's message), and `static InvalidOperationException Wrap(string message, Exception inner)`.

- [ ] **Step 1: Pinning tests** (they pass today — this is a refactor; they must still pass after):

```csharp
public sealed class ConverterTests
{
	private static readonly EventConverterDomain Domain = new(
		new CacheTypeResolver(new Dictionary<string, Type> { [nameof(SqliteDeposited)] = typeof(SqliteDeposited) }),
		new DefaultJsonSerializerContext(new JsonSerializerOptions { TypeInfoResolver = SqliteEventsJsonContext.Default }));

	[Fact] // guard
	public void Domain_RoundTrips()
	{
		var deposited = new SqliteDeposited { StreamId = Guid.CreateVersion7(), StreamVersion = 3, Amount = 4.5m };

		var read = (SqliteDeposited)Domain.ConvertDataToEvent(Domain.ConvertEventToData(deposited));

		Assert.Equal((deposited.EventId, deposited.StreamId, 3L, 4.5m), (read.EventId, read.StreamId, read.StreamVersion, read.Amount));
	}

	[Fact] // guard
	public void Domain_UnknownEventName_ThrowsInvalidOperation()
	{
		DataEventDomain entity = Domain.ConvertEventToData(new SqliteDeposited { StreamId = Guid.CreateVersion7(), Amount = 1m });

		Assert.Throws<InvalidOperationException>(() => Domain.ConvertDataToEvent(entity with { EventName = "Nope" }));
	}
}
```

(If `DataEventDomain` is not a record, create a new entity copying the fields with `EventName = "Nope"`.) Run `bash $W/green.sh "FullyQualifiedName~ConverterTests"` → pass (guards, ledger).

- [ ] **Step 2: Implement** `JsonEventPayload` holding `_typeResolver`, `_context`; `Write` = `JsonSerializer.Serialize(value, _context.ResolveJsonTypeInfo(type))`; `Read` = resolve type (`Resolve` or `TryResolve`), `JsonSerializer.Deserialize(data, typeInfo) ?? throw new InvalidOperationException($"Failed to deserialize the event data to {type.Name}.")`. Each converter keeps its public signature and its `catch (Exception e) when (e is not InvalidOperationException and not ValidationException)` wrapping with the same messages, and delegates the JSON work to `_payload`. `EventConverterInbox` does not serialize: unchanged.

- [ ] **Step 3: Run** the whole suite → 0 warnings, all pass. **Commit** ("Converters share one JSON payload helper (System.Events E2c)" + trailer).

---

### Task 4: Publisher and registries dispatch from cached snapshots

**Files:** Modify `System.Events/EventPublisherSubscriber.cs`, `System.Events/IEventConsumerRegistry.cs`. Tests: `System.Events.Tests/EventPublisherSnapshotTests.cs` (create), `System.Events.Tests/EventConsumerRegistryTests.cs`.

**Interfaces — Produces:** `DynamicEventConsumerRegistry.Version` (`internal long`), polymorphic `DynamicEventConsumerRegistry.GetWrappers`.

- [ ] **Step 1: Tests**

```csharp
public sealed class EventPublisherSnapshotTests
{
	[Fact] // guard: a snapshot must be invalidated
	public async Task SubscribeAfterTheFirstPublish_IsSeen()
	{
		using var publisher = new EventPublisherSubscriber(new DynamicEventConsumerRegistry());
		int calls = 0;
		await publisher.PublishAsync(new SnapshotProbe());
		publisher.Subscribe<SnapshotProbe>(_ => calls++);

		await publisher.PublishAsync(new SnapshotProbe());

		Assert.Equal(1, calls);
	}

	[Fact] // guard
	public async Task UnsubscribeAfterTheFirstPublish_IsNotCalled()
	{
		using var publisher = new EventPublisherSubscriber(new DynamicEventConsumerRegistry());
		int calls = 0;
		Action<SnapshotProbe> handler = _ => calls++;
		publisher.Subscribe(handler);
		await publisher.PublishAsync(new SnapshotProbe());
		publisher.Unsubscribe(handler);

		await publisher.PublishAsync(new SnapshotProbe());

		Assert.Equal(1, calls);
	}

	[Fact]
	public async Task ConcurrentSubscribeAndPublish_NeverThrows()
	{
		using var publisher = new EventPublisherSubscriber(new DynamicEventConsumerRegistry());
		using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(1));
		Task churn = Task.Run(() =>
		{
			while (!stop.IsCancellationRequested)
			{
				Action<SnapshotProbe> handler = _ => { };
				publisher.Subscribe(handler);
				publisher.Unsubscribe(handler);
			}
		});

		while (!stop.IsCancellationRequested)
		{
			await publisher.PublishAsync(new SnapshotProbe());
		}

		await churn;
	}

	private sealed record SnapshotProbe : EventBase;
}
```

(Use the event base the other publisher tests use.) In `EventConsumerRegistryTests.cs` add:

```csharp
	[Fact]
	public void Dynamic_GetWrappers_IsPolymorphic()
	{
		var sut = new DynamicEventConsumerRegistry();
		sut.Register<RegistryBaseEvent>([]);

		Assert.Single(((IEventConsumerRegistry)sut).GetWrappers(typeof(RegistryDerivedEvent)));
	}

	[Fact] // guard: the composite cache must see a later registration
	public void Composite_SeesARegistrationAfterTheFirstLookup()
	{
		var dynamicRegistry = new DynamicEventConsumerRegistry();
		var sut = new CompositeEventConsumerRegistry(new StaticEventConsumerRegistry(new ServiceCollection().BuildServiceProvider()), dynamicRegistry);
		Assert.Empty(sut.GetWrappers(typeof(RegistryDerivedEvent)));

		dynamicRegistry.Register<RegistryDerivedEvent>([]);

		Assert.Single(sut.GetWrappers(typeof(RegistryDerivedEvent)));
	}

	private record RegistryBaseEvent : EventBase;
	private sealed record RegistryDerivedEvent : RegistryBaseEvent;
```

- [ ] **Step 2: Run** `bash $W/green.sh "FullyQualifiedName~EventPublisherSnapshotTests|FullyQualifiedName~EventConsumerRegistryTests"`. Expected: `Dynamic_GetWrappers_IsPolymorphic` FAILS (exact-type lookup); the others pass (guards). Ledger.

- [ ] **Step 3: Implement.**
  - `EventPublisherSubscriber`: replace `ConcurrentDictionary<Type, EventHandlerCollection>` with `private readonly Lock _gate = new(); private readonly Dictionary<Type, HandlerSet> _handlers = []; private long _version; private readonly ConcurrentDictionary<Type, Snapshot> _snapshots = new();` where `HandlerSet` holds three `List<(object Handler, Func<IEvent, CancellationToken, Task> Invoker)>` (sync, async, service; adding a handler object already present is a no-op, as the `TryAdd` it replaces) and `private sealed record Snapshot(long Version, Func<IEvent, CancellationToken, Task>[] Invokers)`. Subscribe/Unsubscribe mutate under `_gate` and `Interlocked.Increment(ref _version)`. Publish:

```csharp
		Type eventType = @event.GetType();
		Func<IEvent, CancellationToken, Task>[] invokers = InvokersOf(eventType);
		IReadOnlyList<IEventConsumerWrapper> wrappers = handlerRegistry.GetWrappers(eventType);

		if (invokers.Length == 0)
		{
			if (wrappers.Count == 0)
			{
				Trace.WriteLine($"No handlers found for event type {eventType.Name}. Event ID: {@event.EventId}");
				return;
			}

			await ConsumeInOrderAsync(wrappers, @event, cancellationToken).ConfigureAwait(false);
			return;
		}

		var tasks = new Task[invokers.Length + (wrappers.Count > 0 ? 1 : 0)];
		for (int i = 0; i < invokers.Length; i++)
		{
			tasks[i] = Invoke(invokers[i], @event, cancellationToken);   // a synchronous throw becomes a faulted task
		}

		if (wrappers.Count > 0)
		{
			tasks[^1] = ConsumeInOrderAsync(wrappers, @event, cancellationToken);
		}

		await (tasks.Length == 1 ? tasks[0] : Task.WhenAll(tasks)).ConfigureAwait(false);
```

    `InvokersOf(type)`: read `long version = Interlocked.Read(ref _version)`; return the cached snapshot's array when its `Version == version`; otherwise, under `_gate`, rebuild (for each `(subscribedType, set)` in `_handlers` where `subscribedType.IsAssignableFrom(type)`, append the set's sync, then async, then service invokers — the order of today's `Invokers`), store `new Snapshot(Interlocked.Read(ref _version), array)` and return it. `Invoke` wraps the call in `try { return invoker(e, ct); } catch (Exception ex) { return Task.FromException(ex); }` with the existing CA1031 pragma and justification. `Dispose` clears `_handlers` and `_snapshots` under the gate. `SubscriptionToken` is unchanged.
  - `DynamicEventConsumerRegistry`: `internal long Version => Interlocked.Read(ref _version);`; `Register`/`Unregister` bump `_version` and clear `_resolved`; add `public IReadOnlyList<IEventConsumerWrapper> GetWrappers(Type eventType) => _resolved.GetOrAdd(eventType, static (type, mapper) => StaticEventConsumerRegistry.ResolveWrappers(mapper, type), _mapper);` (`_mapper` is a `ConcurrentDictionary`, an `IReadOnlyDictionary`).
  - `CompositeEventConsumerRegistry.GetWrappers`: cache `ConcurrentDictionary<Type, (long Version, IEventConsumerWrapper[] Wrappers)>`; recompute when `dynamicRegistry.Version` differs; the merge rule is unchanged (dynamic first, static wrappers of event types the dynamic list does not have).

- [ ] **Step 4: Run** the Step 2 command → all pass; the whole suite → 0 warnings, all pass. **Commit** ("Publisher and registries dispatch from cached per-type snapshots (System.Events E2c)" + trailer).

---

### Task 5: Aggregate and domain minors

**Files:** Modify `System.Events/Domain/Aggregate.cs`, `System.Events/Domain/AggregateStateContext.cs`, `System.Events/DomainEvents/IDomainEvent.cs`, `System.Events/DomainEvents/IEventStore.cs` (docs). Tests: `System.Events.Tests/AggregateBehaviorTests.cs`, create `System.Events.Tests/AggregateStateContextTests.cs`.

- [ ] **Step 1: Failing tests** (in `AggregateBehaviorTests`, reusing its `Cascade`-style test aggregates, or a local one with `On<…>` handlers):

```csharp
	[Fact]
	public void AppendingAnEventOfAnotherStream_Throws()
	{
		var shop = new Cascade();
		shop.Start(Guid.CreateVersion7());

		Assert.Throws<ArgumentException>(() => shop.AppendEvent(new CascadeFollowed { StreamId = Guid.CreateVersion7() }));
	}

	[Fact]
	public void OutOfOrderHistory_ReplaysInVersionOrder_WithoutSortingTheCallersArray()
	{
		var original = new Cascade();
		original.Start(Guid.CreateVersion7());   // CascadeStarted v0, CascadeFollowed v1
		IDomainEvent[] reversed = [.. original.GetUncommittedEvents().Reverse()];

		var replayed = new Cascade();
		replayed.LoadFromHistory(reversed);

		Assert.Equal(1, replayed.StreamVersion);
		Assert.Equal(1L, reversed[0].StreamVersion);   // today the caller's array is sorted in place
	}

	[Fact]
	public void EventsWithoutMetadata_ShareOneEmptyDictionary() =>
		Assert.Same(new CascadeStarted().Metadata, new CascadeFollowed().Metadata);
```

`AggregateStateContextTests.cs`:

```csharp
public sealed class AggregateStateContextTests
{
	[Fact]
	public void Construction_CallsNoVirtualHookAndRaisesNoEvent()
	{
		var context = new ProbeContext();

		Assert.Empty(context.Calls);
	}

	[Fact]
	public void InitialState_IsNotATransition() =>
		Assert.IsType<Draft>(new RejectingContext().CurrentState);

	[Fact]
	public void TransitionHandlers_RunOutsideTheLock()
	{
		var context = new ProbeContext();
		bool readFromAnotherThread = false;
		context.StateTransitioned += (_, _) => readFromAnotherThread = Task.Run(() => context.CurrentState).Wait(TimeSpan.FromSeconds(2));

		context.TransitionToState(new Submitted());

		Assert.True(readFromAnotherThread);
	}

	private abstract class ProbeState : State<ProbeContextBase>;
	private sealed class Draft : ProbeState;
	private sealed class Submitted : ProbeState;

	private abstract class ProbeContextBase() : AggregateStateContext<ProbeState>(new Draft());

	private sealed class ProbeContext : ProbeContextBase
	{
		public List<string> Calls { get; } = [];
		protected override bool CanTransitionTo(ProbeState newState) { Calls?.Add(nameof(CanTransitionTo)); return true; }
		protected override void OnStateTransitioning(ProbeState? currentState, ProbeState newState) => Calls?.Add(nameof(OnStateTransitioning));
	}

	private sealed class RejectingContext : ProbeContextBase
	{
		protected override bool CanTransitionTo(ProbeState newState) => false;
	}
}
```

(Adjust `State<T>` / `IState` base names to those System.States defines — see `System.Events/README.md` "Aggregate State Machine"; `Calls?.` because the field is null while the base constructor runs today.)

- [ ] **Step 2: Run RED** (`FullyQualifiedName~AggregateBehaviorTests|FullyQualifiedName~AggregateStateContextTests`). Expected: `AppendingAnEventOfAnotherStream_Throws`, `EventsWithoutMetadata_ShareOneEmptyDictionary`, `OutOfOrderHistory_…` (the caller's array was sorted), `Construction_CallsNoVirtualHookAndRaisesNoEvent` (a hook recorded), `InitialState_IsNotATransition` (throws), `TransitionHandlers_RunOutsideTheLock` (Wait times out) fail. Ledger.

- [ ] **Step 3: Implement.**
  - `Aggregate.AppendVersioningEvent`: after the replay check, `if (StreamId != Guid.Empty && @event.StreamId != Guid.Empty && @event.StreamId != StreamId) throw new ArgumentException($"The event belongs to stream {@event.StreamId}, not to {StreamId}.", nameof(@event));`
  - `Aggregate.LoadFromHistory(IEnumerable)`: sort only when needed:

```csharp
		Span<IDomainEvent> span = eventsArray.AsSpan();
		for (int i = 1; i < span.Length; i++)
		{
			if (span[i - 1].StreamVersion > span[i].StreamVersion)
			{
				// Out of order: sort a copy, never the caller's array.
				span = ((IDomainEvent[])eventsArray.Clone()).AsSpan();
				span.Sort(static (a, b) => a.StreamVersion.CompareTo(b.StreamVersion));
				break;
			}
		}
```

    (Today it sorts the caller's array in place when it is an `IDomainEvent[]`; sorting a copy fixes that side effect too.)
  - `DomainEvent.Metadata` default: `ReadOnlyDictionary<string, object?>.Empty` (`using System.Collections.ObjectModel;`); check `grep -rn "Metadata" System.Events --include=*.cs` for a cast to `Dictionary<` (there must be none; `WithMetadata` copies). Document on `IDomainEvent.Metadata`: "Values read back from storage are `JsonElement`s."
  - `AggregateStateContext`: the constructor sets the initial state directly — `_currentState = initialState ?? throw …; initialState.EnterStateContext(this);` — without `CanTransitionTo`, hooks or events. `TransitionToState`: under `_stateLock` compute `previousState`, check `CanTransitionTo`, swap `_currentState`; outside the lock call `OnStateTransitioning`, raise `StateTransitioning`, `previousState?.ExitStateContext(this)`, `state.EnterStateContext(this)`, `OnStateTransitioned`, raise `StateTransitioned`, in today's order. Document that hooks and events run outside the lock.
  - `IEventStore`: make the `DeleteStreamAsync`/`TruncateStreamAsync` docs match `EventStore` (soft delete hides the stream and its snapshots; hard delete removes events and snapshots; truncate removes the events **before** `TruncateBeforeVersion`).

- [ ] **Step 4: Run GREEN**, whole suite → 0 warnings, all pass. **Commit** ("Aggregate: no sort of ordered history, foreign-stream events rejected; state context without constructor hooks (System.Events E2c)" + trailer).

---

### Task 6: Scheduler — first-attempt health, batched failures, parked only when matched; outbox minors

**Files:** Modify `System.Events/IntegrationEvents/Scheduler.cs`, `Scheduler.Logging.cs`, `SchedulerOptions.cs`, `System.Events/Data/OutboxStore.cs`; create `System.Events/IntegrationEvents/IOutboxFailureRecorder.cs`. Tests: `System.Events.Tests/SchedulerDeliveryTests.cs`, `System.Events.Tests/OutboxClaimTests.cs`, `System.Events.Tests/Support/CommandHook.cs` (add a counter).

**Interfaces — Produces:** `internal interface IOutboxFailureRecorder { Task<IReadOnlyCollection<Guid>> FailMatchedAsync(IReadOnlyList<FailedOutboxEvent> failures, CancellationToken cancellationToken); }` implemented by `OutboxStore` (its `FailAsync` calls it and discards the result).

- [ ] **Step 1: Failing tests.** `SchedulerDeliveryTests`:

```csharp
	[Fact]
	public async Task PoisonEventRetries_DoNotFailTheRun_NorOpenTheBreaker()
	{
		var outbox = new FakeOutbox(eventCount: 2, attempts: 2);
		using Scheduler scheduler = Create(new Publisher(fail: _ => true), outbox, o => { o.BatchSize = 1; o.CircuitBreakerFailureThreshold = 1; });

		await scheduler.ScheduleAsync();
		await scheduler.ScheduleAsync();   // breaker still closed: claims again

		Assert.Equal(0, scheduler.ConsecutiveFailures);
		Assert.Equal(2, outbox.ClaimCallCount);
	}

	[Fact]
	public async Task MixedRun_FirstAttemptsDecide_AndParkedCountsOnce()
	{
		// two first attempts (one fails) + one retry at the limit that fails: not a failed run (1 of 2 first attempts),
		// one parked event.
		var outbox = new FakeOutbox(new[] { 1, 1, 3 });
		int calls = 0;
		using Scheduler scheduler = Create(new Publisher(fail: _ => Interlocked.Increment(ref calls) != 2), outbox,
			o => { o.MaxSchedulerRetries = 3; o.MaxConcurrentProcessors = 1; });

		await scheduler.ScheduleAsync();

		Assert.Equal(0, scheduler.ConsecutiveFailures);
		Assert.Equal(1, scheduler.ParkedEvents);
	}

	[Fact]
	public async Task RunFailures_AreRecordedInOneCall()
	{
		var outbox = new FakeOutbox(eventCount: 3);
		using Scheduler scheduler = Create(new Publisher(fail: _ => true), outbox, o => o.BatchSize = 10);

		await scheduler.ScheduleAsync();

		Assert.Equal(1, outbox.FailCallCount);
		Assert.Equal(3, outbox.Failures.Count);
	}

	[Fact]
	public async Task LostLease_IsNotCountedAsParked()
	{
		var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 30, 12, 0, 0, TimeSpan.Zero));
		using var database = new SqliteEventsDatabase();
		var logger = new ListLogger<Scheduler>();
		ServiceProvider? provider = null;
		var publisher = new Publisher(onPublishAsync: async _ =>
		{
			clock.Advance(TimeSpan.FromMinutes(10));          // this worker's lease expires...
			await using AsyncServiceScope rival = provider!.CreateAsyncScope();
			await rival.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(10, TimeSpan.FromMinutes(5));  // ...and another worker takes the event
			throw new InvalidOperationException("broker down");
		});
		provider = database.CreateProvider(configure: services => services.AddSingleton<TimeProvider>(clock).AddSingleton<IEventPublisher>(publisher));
		await using (AsyncServiceScope seed = provider.CreateAsyncScope())
		{
			await seed.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync([new SqliteShipped { Reference = "lost" }]);
		}

		using var scheduler = new Scheduler(provider.GetRequiredService<IServiceScopeFactory>(),
			new ChangeableOptionsMonitor(new SchedulerOptions { MaxSchedulerRetries = 1 }), logger, clock);
		await scheduler.ScheduleAsync();
		await provider.DisposeAsync();

		Assert.Equal(0, scheduler.ParkedEvents);
		Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains("parked", StringComparison.OrdinalIgnoreCase));
	}

	[Fact]
	public void ClaimLease_MustBePositive() =>
		Assert.Throws<ArgumentOutOfRangeException>(() => new SchedulerOptions { ClaimLease = TimeSpan.Zero });
```

Extend the test doubles: `FakeOutbox` gets a second constructor `FakeOutbox(int[] attemptsPerEvent)` (one event per entry, with that attempt count), a `FailCallCount` incremented per `FailAsync` call; `Publisher` gets `Func<IEvent, Task>? onPublishAsync = null` awaited first. `OutboxClaimTests`:

```csharp
	[Fact]
	public async Task CountParked_IncludesPendingRowsOverTheLimit()
	{
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim first = await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease));
		await WithOutboxAsync(outbox => outbox.FailAsync([new FailedOutboxEvent(shipped.EventId, "x") { ClaimId = first.ClaimId }]));
		_clock.Advance(TimeSpan.FromHours(1));
		OutboxClaim second = await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease));
		await WithOutboxAsync(outbox => outbox.ReleaseAsync(second.ClaimId, [shipped.EventId]));   // PENDING, 1 attempt

		Assert.Equal(1, await WithOutboxAsync(outbox => outbox.CountParkedAsync(maxAttempts: 1)));
	}

	[Fact]
	public async Task Fail_ReadsTheAttemptsOfAllFailuresInOneQuery()
	{
		SqliteShipped[] events = [await EnqueueAsync(), await EnqueueAsync(), await EnqueueAsync()];
		OutboxClaim claim = await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease));
		_counter.Reset();

		await WithOutboxAsync(outbox => outbox.FailAsync([.. events.Select(e => new FailedOutboxEvent(e.EventId, "x") { ClaimId = claim.ClaimId })]));

		Assert.Equal(1, _counter.Count(context => context.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)));
	}
```

For the second test add to `Support/CommandHook.cs` a `CommandCounter` (singleton: `Reset()`, `Count(Func<DataCommandContext, bool>)` over a locked list of seen contexts) and a `CountingInterceptor(CommandCounter counter)` recording in `CommandExecutingAsync`; register them in `OutboxClaimTests`'s provider next to the hook (`services.AddSingleton(_counter)`, `data.AddInterceptor<CountingInterceptor>()`).

- [ ] **Step 2: Run RED** (`FullyQualifiedName~SchedulerDeliveryTests|FullyQualifiedName~OutboxClaimTests`). Expected failures: the five scheduler tests above (poison counts; mixed counts; FailCallCount 3; lost lease parked; no throw) and the two outbox tests (0 ≠ 1; 3 selects). Ledger.

- [ ] **Step 3: Implement.**
  - `SchedulerOptions.ClaimLease`: `get => field; set => field = value is { } lease && lease <= TimeSpan.Zero ? throw new ArgumentOutOfRangeException(nameof(value), lease, "The claim lease must be positive.") : value;` (C# `field` keyword; the repo uses C# latest).
  - `OutboxStore`: implements `IOutboxFailureRecorder`. `FailMatchedAsync`: one query `Where(e => ids.Contains(e.KeyId))` projecting `KeyId`, `ClaimId`, `AttemptCount` (full entity is fine), keep the rows whose `ClaimId` matches the failure's fence (`Guid.Empty`/null = no fence); per matched row the same fenced update as today; return the matched ids. `FailAsync` → `_ = await FailMatchedAsync([.. failures], ct)`. `CountParkedAsync`: `e.AttemptCount >= maxAttempts && e.Status != PROCESSED && !(e.Status == PROCESSING && e.NextAttemptOn != null && e.NextAttemptOn > now)` (also exclude `DELETED`).
  - `Scheduler`: `ProcessEventAsync` no longer calls `FailAsync`; it returns `(Outcome, string? Error)`; the run collects failures and, after `Parallel.ForEachAsync` (also in the cancellation path, before releasing), records them in one scope with one call: `outbox is IOutboxFailureRecorder recorder ? await recorder.FailMatchedAsync(failures, None) : (await outbox.FailAsync(failures, None), all ids)` (errors logged, never thrown, as `MarkEventAsErrorSafeAsync` did). Parking: an event is parked when it failed, its id was matched, and its attempts `>= MaxSchedulerRetries` → `ParkedEvents++` and the warning. `RecordRun` counts first attempts only: `firstAttempts = events whose AttemptCounts[id] == 1 (or no entry)`, `failedFirst = those that failed`; `failedFirst * 2 > firstAttempts` (with `firstAttempts > 0`) → failed run; `failedFirst == firstAttempts && firstAttempts > 0` → breaker failure; otherwise, when at least one event published → reset + breaker success; a run of failed retries only leaves the count as it is. `_retriesDueTicks` keeps its E2b meaning for failed, non-parked events.

- [ ] **Step 4: Run GREEN**, whole suite → 0 warnings, all pass (the E2b scheduler tests still pass; `RunWhereEveryEventFailed…` and friends use first attempts). **Commit** ("Scheduler health on first attempts; failures recorded in one call; parked only when matched (System.Events E2c)" + trailer).

---

### Task 7: Inbox, savepoint and concurrency minors

**Files:** Modify `System.Events/Data/InboxStore.cs`, `System.Events/Data/SavepointInsert.cs`, `System.Events/Data/EventStore.cs`. Tests: `System.Events.Tests/InboxProtocolTests.cs`, create `System.Events.Tests/Support/Stub.cs`, `System.Events.Tests/SavepointTests.cs`.

- [ ] **Step 1: Failing tests.** `InboxProtocolTests`:

```csharp
	[Fact]
	public async Task Suspension_ThatMatchedNoRow_ReportsProcessingAndLogsNothing()
	{
		SqliteShipped shipped = New();
		InboxReceiveResult last = default;
		for (int attempt = 0; attempt < 3; attempt++)
		{
			last = await ReceiveAsync(shipped);   // the third receive holds attempt 3 (= MaxAttempts)
			if (attempt < 2) { await FailAsync(shipped); _clock.Advance(TimeSpan.FromHours(1)); }
		}

		_clock.Advance(Lease + TimeSpan.FromSeconds(1));   // its lease expires: the next receive would suspend it...
		_hook.Once(context => CommandHook.IsUpdateOf(context, "EventInbox"), async () =>
		{
			await using AsyncServiceScope late = _provider.CreateAsyncScope();   // ...but the holder completes first
			await late.ServiceProvider.GetRequiredService<IInboxStore>()
				.CompleteAsync(CancellationToken.None, new CompletedInboxEvent(shipped.EventId, "billing") { ClaimId = last.ClaimId });
		});
		int warnings = _logger.Entries.Count(entry => entry.Level == LogLevel.Warning);

		Assert.Equal(EventStatus.PROCESSING, (await ReceiveAsync(shipped)).Status);
		Assert.Equal(warnings, _logger.Entries.Count(entry => entry.Level == LogLevel.Warning));
	}
```

`Support/Stub.cs` (reflection-based `DispatchProxy`, test-only):

```csharp
using System.Reflection;

namespace System.Events.Tests.Support;

/// <summary>Builds an interface stub whose calls go to one handler (method name → result).</summary>
internal static class Stub
{
	public static T Of<T>(Func<MethodInfo, object?[]?, object?> handler) where T : class
	{
		T proxy = DispatchProxy.Create<T, StubProxy>();
		((StubProxy)(object)proxy).Handler = handler;
		return proxy;
	}
}

#pragma warning disable CA1852 // DispatchProxy requires a non-sealed proxy type
internal class StubProxy : DispatchProxy
#pragma warning restore CA1852
{
	public Func<MethodInfo, object?[]?, object?> Handler { get; set; } = (method, _) => throw new NotSupportedException(method.Name);

	protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Handler(targetMethod!, args);
}
```

`SavepointTests.cs`:

```csharp
public sealed class SavepointTests
{
	[Fact]
	public async Task FailedSavepointRollback_KeepsTheInsertFailure()
	{
		var failure = new SqliteException("UNIQUE constraint failed", 19);
		var rollback = new InvalidOperationException("rollback failed");
		IDataTransaction savepoint = Stub.Of<IDataTransaction>((method, _) => method.Name switch
		{
			nameof(IDataTransaction.RollbackAsync) => Task.FromException(rollback),
			nameof(IAsyncDisposable.DisposeAsync) => ValueTask.CompletedTask,
			_ => throw new NotSupportedException(method.Name),
		});
		IDataConnectionScope connection = Stub.Of<IDataConnectionScope>((method, _) =>
			method.Name == nameof(IDataConnectionScope.BeginSavepointAsync) ? Task.FromResult(savepoint) : throw new NotSupportedException(method.Name));
		IDataRepository<DataEventInbox> repository = Stub.Of<IDataRepository<DataEventInbox>>((method, _) => method.Name switch
		{
			"QueryFirstOrDefaultAsync" => Task.FromResult<DataEventInbox?>(null),
			"InsertAsync" => Task.FromException<int>(failure),
			_ => throw new NotSupportedException(method.Name),
		});
		IDataUnitOfWork unitOfWork = Stub.Of<IDataUnitOfWork>((method, _) => method.Name switch
		{
			"get_HasActiveTransaction" => true,
			"get_ConnectionScope" => connection,
			"GetRepository" => repository,
			_ => throw new NotSupportedException(method.Name),
		});
		using var database = new SqliteEventsDatabase();
		await using ServiceProvider provider = database.CreateProvider();
		var inbox = new InboxStore<DataEventInbox>(unitOfWork, provider.GetRequiredService<IEventConverterProvider>());

		AggregateException both = await Assert.ThrowsAsync<AggregateException>(() => inbox.ReceiveAsync(new SqliteShipped { Reference = "sp" }, "billing"));

		Assert.Equal([failure, rollback], both.InnerExceptions);
	}
}
```

(If `DispatchProxy` does not route a default interface member such as `BeginSavepointAsync`, ledger it and give the stub's handler the member it does call.)

- [ ] **Step 2: Run RED** (`FullyQualifiedName~InboxProtocolTests|FullyQualifiedName~SavepointTests`): the suspension test fails (`SUSPENDED` + a warning); the savepoint test fails (the rollback exception surfaces alone). Ledger.

- [ ] **Step 3: Implement.**
  - `InboxStore.ReceiveAsync`: the suspending update's affected count; `0` → `return new InboxReceiveResult(eventId, EventStatus.PROCESSING);` without logging.
  - `SavepointInsert`: around the rollback: `try { await savepoint.RollbackAsync(CancellationToken.None)… } catch (Exception rollbackFailure) { throw new AggregateException("The insert failed and its savepoint could not be rolled back.", exception, rollbackFailure); }` (CA1031 pragma with a justification if flagged).
  - `EventStore.AppendToStreamAsync` (the lost-race branch): treat `failure.SqlState is "23505" or "40001"` as a concurrency conflict even when `actual == current`:

```csharp
			long actual = await GetStreamVersionCoreAsync(request.StreamId, includeDeleted: true, cancellationToken).ConfigureAwait(false);
			// Under PostgreSQL REPEATABLE READ/SERIALIZABLE the re-read sees the transaction's snapshot, not the winner: the
			// unique violation (23505) or serialization failure (40001) itself says the version moved.
			if (actual != current || failure.SqlState is "23505" or "40001")
			{
				throw new EventStreamConcurrencyException(request.StreamId, request.ExpectedVersion ?? current, actual, failure);
			}
```

- [ ] **Step 4: Run GREEN**, whole suite → 0 warnings, all pass. **Commit** ("Inbox, savepoint and lost-race minors (System.Events E2c)" + trailer).

---

### Task 8: Table scripts and migration

**Files:** Modify `System.Events/Data/Scripts/SqlServerEventTableScripts.cs`, `PostgreSqlEventTableScripts.cs`, `SqliteEventTableScripts.cs`. Tests: `System.Events.Tests/InboxAndScriptTests.cs`, create `System.Events.IntegrationTests/SchemaTests.cs`, modify `System.Events.IntegrationTests/DeliveryTests.cs`.

**Interfaces — Produces:** the MIGRATION SQL blocks of Task 10 (the same statements the integration test runs; keep them in one place: `SchemaTests.CheapMigration(dialect)` returns the block text, and Task 10 copies it verbatim).

- [ ] **Step 1: Failing script tests** (`InboxAndScriptTests`):

```csharp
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

		Assert.Contains("IX_EventSnapshot_OwnerId_Sequence", script, StringComparison.Ordinal);
		Assert.DoesNotContain("IX_EventDomain_StreamId]", script.Replace("\"", "]", StringComparison.Ordinal), StringComparison.Ordinal);
		Assert.DoesNotContain("_Status_NextAttemptOn", script, StringComparison.Ordinal);
	}

	[Fact]
	public void SqlServerScript_ClustersOnSequence()
	{
		string script = new SqlServerEventTableScripts().GetCreateAllTablesScript();

		Assert.Equal(3, Regex.Count(script, @"\[KeyId\] UNIQUEIDENTIFIER NOT NULL PRIMARY KEY NONCLUSTERED"));
		Assert.Equal(4, Regex.Count(script, @"CREATE UNIQUE CLUSTERED INDEX \[IX_\{?\w*_Sequence\]"));
	}
```

(Adjust the second regex to the templated names once written: `CREATE UNIQUE CLUSTERED INDEX [IX_EventDomain_Sequence]` etc. with the default names.) Run → RED (the index is missing, the redundant ones are present, keys are clustered). Ledger.

- [ ] **Step 2: Implement the scripts.**
  - SQL Server: `PRIMARY KEY` → `PRIMARY KEY NONCLUSTERED` on the domain, outbox and snapshot tables; every `CREATE INDEX [IX_{{t}}_Sequence] … ([Sequence])` → `CREATE UNIQUE CLUSTERED INDEX [IX_{{t}}_Sequence] … ([Sequence])` for the four tables (add the snapshot table's, which has none today); add `IF NOT EXISTS (…'IX_{{eventSnapshot}}_OwnerId_Sequence'…) CREATE INDEX [IX_{{eventSnapshot}}_OwnerId_Sequence] ON [{{schema}}].[{{eventSnapshot}}] ([OwnerId], [Sequence] DESC);`; delete the `IX_{{eventDomain}}_StreamId` and both `IX_…_Status_NextAttemptOn` statements.
  - PostgreSQL and SQLite: add `CREATE INDEX IF NOT EXISTS "IX_{{eventSnapshot}}_OwnerId_Sequence" ON … ("OwnerId", "Sequence" DESC);`; delete the `StreamId` and `Status_NextAttemptOn` index lines.
  - Run the Step 1 tests → GREEN; whole suite green.

- [ ] **Step 3: Integration tests** — `SchemaTests.cs` (abstract base over `EventsFixture`, SQL Server and PostgreSQL subclasses, as `DeliveryTests`):

```csharp
	[Fact]
	public async Task CheapMigrationBlock_LeavesTheStoresWorking()
	{
		// Recreate the redundant 10.0/E2b indexes, run the cheap block, then use the stores.
		await ExecuteAsync(Fixture, LegacyIndexes(Fixture.DatabaseDialect));
		await ExecuteAsync(Fixture, CheapMigration(Fixture.DatabaseDialect));

		await using ServiceProvider provider = Fixture.CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		Guid id = Guid.CreateVersion7();
		await scope.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(
			new AppendRequest { StreamId = id, Events = [new IntegrationDeposited { StreamId = id, Amount = 1m }], ExpectedVersion = -1 });
		Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<IEventStore>().GetStreamVersionAsync(id));
	}

	internal static string CheapMigration(SqlDialect dialect) => dialect == SqlDialect.SqlServer
		? """
		  IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_EventSnapshot_OwnerId_Sequence' AND object_id = OBJECT_ID('[Event].[EventSnapshot]'))
		      CREATE INDEX [IX_EventSnapshot_OwnerId_Sequence] ON [Event].[EventSnapshot] ([OwnerId], [Sequence] DESC);
		  DROP INDEX IF EXISTS [IX_EventDomain_StreamId] ON [Event].[EventDomain];
		  DROP INDEX IF EXISTS [IX_EventInbox_Status_NextAttemptOn] ON [Event].[EventInbox];
		  DROP INDEX IF EXISTS [IX_EventOutbox_Status_NextAttemptOn] ON [Event].[EventOutbox];
		  """
		: """
		  CREATE INDEX IF NOT EXISTS "IX_EventSnapshot_OwnerId_Sequence" ON "Event"."EventSnapshot" ("OwnerId", "Sequence" DESC);
		  DROP INDEX IF EXISTS "Event"."IX_EventDomain_StreamId";
		  DROP INDEX IF EXISTS "Event"."IX_EventInbox_Status_NextAttemptOn";
		  DROP INDEX IF EXISTS "Event"."IX_EventOutbox_Status_NextAttemptOn";
		  """;

	private static string LegacyIndexes(SqlDialect dialect) => dialect == SqlDialect.SqlServer
		? "CREATE INDEX [IX_EventDomain_StreamId] ON [Event].[EventDomain] ([StreamId]);"
		: "CREATE INDEX IF NOT EXISTS \"IX_EventDomain_StreamId\" ON \"Event\".\"EventDomain\" (\"StreamId\");";
```

(`ExecuteAsync(EventsFixture fixture, string sql)` opens `fixture.OpenDataSource()`, runs the text as one command.) SQL Server only:

```csharp
	[Fact]
	public async Task Keys_AreNonClustered_AndSequenceIsClustered()
	{
		var indexes = new List<(string Table, string Name, string Type, bool Unique, bool PrimaryKey)>();
		await using DbDataSource dataSource = Fixture.OpenDataSource();
		await using DbConnection connection = await dataSource.OpenConnectionAsync();
		await using DbCommand query = connection.CreateCommand();
		query.CommandText = "SELECT OBJECT_NAME(object_id), name, type_desc, is_unique, is_primary_key FROM sys.indexes " +
			"WHERE OBJECT_SCHEMA_NAME(object_id) = 'Event' AND name IS NOT NULL";
		await using (DbDataReader reader = await query.ExecuteReaderAsync())
		{
			while (await reader.ReadAsync())
			{
				indexes.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3), reader.GetBoolean(4)));
			}
		}

		foreach (string table in new[] { "EventDomain", "EventOutbox", "EventSnapshot" })
		{
			Assert.Equal("NONCLUSTERED", indexes.Single(i => i.Table == table && i.PrimaryKey).Type);
		}

		foreach (string table in new[] { "EventDomain", "EventInbox", "EventOutbox", "EventSnapshot" })
		{
			var (_, _, type, unique, _) = indexes.Single(i => i.Table == table && i.Name == $"IX_{table}_Sequence");
			Assert.Equal(("CLUSTERED", true), (type, unique));
		}
	}
```

(`EventsFixture` gains `public DbDataSource OpenDataSource() => CreateDataSource(ConnectionString);` and `public SqlDialect DatabaseDialect => Dialect;`; `SchemaTests` uses `DatabaseDialect` where the snippets above say `Fixture.Dialect`.) PostgreSQL only, in `DeliveryTests.PostgreSqlDeliveryTests`:

```csharp
	[Fact]
	public async Task LostRace_UnderRepeatableRead_ThrowsTheConcurrencyException()
	{
		var hook = new CommandHook();
		await using ServiceProvider provider = Fixture.CreateProvider(
			configure: services => services.AddSingleton(hook),
			configureData: data => data.AddInterceptor<HookInterceptor>());
		Guid id = Guid.CreateVersion7();
		hook.Once(context => CommandHook.IsInsertInto(context, "EventDomain"), async () =>
		{
			await using AsyncServiceScope rival = provider.CreateAsyncScope();
			await rival.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(
				new AppendRequest { StreamId = id, Events = [new IntegrationDeposited { StreamId = id, Amount = 1m }], ExpectedVersion = -1 });
		});

		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>();
		await using IDataTransaction transaction = await unitOfWork.BeginTransactionAsync(IsolationLevel.RepeatableRead);

		// Our re-read sees the transaction's snapshot (no change): the 23505 itself says the version moved.
		await Assert.ThrowsAsync<EventStreamConcurrencyException>(() =>
			scope.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(
				new AppendRequest { StreamId = id, Events = [new IntegrationDeposited { StreamId = id, Amount = 2m }], ExpectedVersion = -1 }));
	}
```

- [ ] **Step 4: Run** `bash $W/integration.sh > $W/t8-int.log 2>&1; tail -20 $W/t8-int.log` → all pass. **Commit** ("Scripts: snapshot index, non-clustered GUID keys on SQL Server, redundant indexes dropped (System.Events E2c)" + trailer).

---

### Task 9: The "after" numbers

- [ ] **Step 1:** `bash $W/bench.sh after`. Fill the spec's `## Results` "after" columns. A benchmark that got slower or allocates more is a finding: investigate (systematic-debugging) before continuing, and ledger what you found.
- [ ] **Step 2: Commit** ("E2c benchmark results" + trailer).

---

### Task 10: Docs

**Files:** `System.Events/README.md`, `BREAKING-CHANGES.md`, `MIGRATION.md`, `CHANGELOG.md`, `docs/superpowers/backlog/2026-09-29-system-events-e2.md`.

- [ ] **Step 1: README** — DI Registration: `AddXEventUnitOfWork(factory?)` and why (one transaction for events, snapshot and outbox), the plain store registrations, custom entities via the store type (`AddXOutboxStore<OutboxStore<MyOutbox>>()`); remove every factory overload and `EventConsumerRegistry` mention; the scheduler health bullet → first attempts only, a poison event is reported through parking; the schema section → the snapshot index and SQL Server keys; the concurrency paragraph → the `SqlState` note.
- [ ] **Step 2: BREAKING-CHANGES** `## 10.1.0`, an "Xpandables.Events — E2c" group: removed factory overloads (list them) with their replacement; removed `EventConsumerRegistry`, `AddXEventSubscriber(ServiceLifetime)`, `IEventSourcingExtensions.DequeueUncommittedEvents`; the stores and `AggregateStore` take the keyed events unit of work; a consumer registered twice runs once; health counts first attempts; `ClaimLease` must be positive; `AppendVersioningEvent` rejects another stream's event; `AggregateStateContext` constructor and hook order; metadata default instance; scripts. Also edit the E2a/E2b entries that say `[Obsolete]` (`EventConsumerRegistry`, `AddXEventSubscriber(ServiceLifetime)`) to say "removed in E2c".
- [ ] **Step 3: MIGRATION** — an E2c section: the registration replacements (a table: before → after), the cheap index block per dialect (SQL Server and PostgreSQL copied from `SchemaTests.CheapMigration`, SQLite: the same statements without the schema), and the optional heavy SQL Server block:

```sql
-- Optional, heavy: rewrites each table (run in a maintenance window). Repeat for EventOutbox and EventSnapshot.
DECLARE @pk sysname = (SELECT name FROM sys.key_constraints WHERE type = 'PK' AND parent_object_id = OBJECT_ID('[Event].[EventDomain]'));
EXEC('ALTER TABLE [Event].[EventDomain] DROP CONSTRAINT [' + @pk + ']');
ALTER TABLE [Event].[EventDomain] ADD CONSTRAINT [PK_EventDomain] PRIMARY KEY NONCLUSTERED ([KeyId]);
DROP INDEX IF EXISTS [IX_EventDomain_Sequence] ON [Event].[EventDomain];
CREATE UNIQUE CLUSTERED INDEX [IX_EventDomain_Sequence] ON [Event].[EventDomain] ([Sequence]);
-- EventInbox keeps its non-clustered (KeyId, Consumer) key: only the last two statements.
```

  plus the isolation note (REPEATABLE READ/SERIALIZABLE on PostgreSQL map to the concurrency exception; SQL Server SNAPSHOT surfaces the provider exception).
- [ ] **Step 4: CHANGELOG** `### Xpandables.Events — E2c` above E2b, one bullet per change. **Backlog:** E2c done; "E2 complete".
- [ ] **Step 5: Commit** ("Document the System.Events review E2c" + trailer).

---

### Task 11: Dependents

- [ ] `LIBS="AspNetCore.Net/AspNetCore.Net.csproj AotProbe/AotProbe.csproj" TESTS="" bash $W/green.sh > $W/t11.log 2>&1; tail -8 $W/t11.log`. Expected: only the recorded rows (ExportOptions, `ElementCollection.Empty`). A new error from a removed registration overload in AspNetCore.Net → a `pending-adjustments.md` row (other libraries are never edited). Ledger; commit only if pending-adjustments changed.
