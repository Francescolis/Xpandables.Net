# System.Events review E1 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Xpandables.Events builds on Net/Data 10.1.0, flows Xpandables.Generators, and has no reflection path; event consumers are registered by a generated, closed `AddX{Assembly}EventConsumers()`.

**Architecture:** The event entities become `[DataRecord]`s (generated metadata, flowing analyzer reference); every scanning or `MakeGeneric*`/`DynamicInvoke` member is removed; a new `EventConsumerRegistrationGenerator` (gated like `HandlerSourceGenerator`) writes closed consumer registrations, wrapping inbox consumers in `InboxEventConsumerBehavior<,>` through a new closed `AddXInboxEventConsumer<,>()`; `AggregateStore` rolls back uncancellably and does not signal inside an outer transaction.

**Tech Stack:** .NET 10, C# latest, Roslyn incremental generators, Microsoft.Extensions.DependencyInjection, Xpandables.Data over SQLite (Microsoft.Data.Sqlite 10.0.0), xUnit.

**Spec:** `docs/superpowers/specs/2026-09-29-system-events-e1-design.md`

## Global Constraints

- Version stays `10.1.0`; changes are documented in BREAKING-CHANGES `## 10.1.0`, CHANGELOG (`### Xpandables.Events — E1`) and MIGRATION.
- Other libraries are never edited; their breakages and requests go to `docs/superpowers/pending-adjustments.md`.
- Generators: gated, value-equatable models, a tracking name per step.
- Libraries build with 0 warnings (`TreatWarningsAsErrors`); tests run in the `mcr.microsoft.com/dotnet/sdk:10.0` container.
- Files keep their encoding and line endings (UTF-8 BOM + CRLF): after a shell edit run `python $W/crlf.py <file>`.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; nothing is pushed.

`$W` below is `.superpowers/sdd/2026-09-29-system-events-e1`.

**Spec gap closed by this plan:** `AddXEventConverters(params IEnumerable<Assembly>)` also scans (`GetTypes`, `[RequiresUnreferencedCode]`, `[RequiresDynamicCode]`) and is not named in the spec; its goal ("no member depends on reflection") covers it. It becomes a parameterless `AddXEventConverters()` registering the four built-in converters closed (the scan's default assembly was System.Events); custom converters keep `AddXEventConverter<TDataEvent, TEvent, TConverter>()`.

## Review Focus

1. A consumer implementing `IEventConsumer<>` for two events, one integration and one domain, with `IInboxConsumer`: only the integration registration is wrapped (pinned by the generator test `InboxConsumer_WrapsOnlyIntegrationEvents`, Task 3).
2. Two assemblies declaring consumers referenced by one application: two differently named registration classes, no CS0121/CS0101 (pinned by `TwoAssemblies_GetTheirOwnRegistration`, Task 3).
3. A custom entity type (not one of the four built-ins) given to `AddXEventStore<TDomain, TSnapshot>()` without `[DataRecord]`: Data throws its "is not a data record" `InvalidOperationException` at first use — documented in the README (Task 5), not caught.
4. Inside an outer unit of work, integration events reach the outbox and are delivered by the next poll, never lost (pinned by `AppendAsync_InsideAnActiveTransaction_DoesNotSignal` asserting the outbox received them, Task 4).
5. A cancelled append rolls back instead of throwing `OperationCanceledException` from `RollbackAsync` over the original exception (pinned by `AppendAsync_WhenCancelled_RollsBackWithoutTheCallerToken`, Task 4).

---

### Task 0: Workspace and baseline

- [ ] **Step 1:** Copy `.superpowers/sdd/2026-09-29-system-handlers-generators-rereview/crlf.py` to `$W/crlf.py`; copy that plan's `green.sh` to `$W/green.sh` with:

```bash
W=.superpowers/sdd/2026-09-29-system-events-e1
TESTS="${TESTS-System.Generators.Tests/System.Generators.Tests.csproj System.Events.Tests/System.Events.Tests.csproj}"
LIBS="${LIBS-System.Generators/System.Generators.csproj System.Events/System.Events.csproj}"
```

- [ ] **Step 2:** Run: `bash $W/green.sh > $W/baseline.log 2>&1; tail -12 $W/baseline.log`
Expected: `System.Generators: 0 Warning(s) 0 Error(s)`; `System.Events` fails with CS0117 (`RegisterAssemblies`) and CS0411 (`AddXCacheTypeResolver`); Generators `Passed! … 154`; the Events tests do not build. Ledger it.

---

### Task 1: Build on 10.1.0 — data records, flow, stale annotations

**Files:**
- Modify: `System.Events/DependencyInjection/IEventExtensions.cs` (remove `AddXEventTypes` and its doc; remove the "Expression compilation" `[RequiresDynamicCode]` and `RequiresUnreferencedCode` on `AddXEventStore`, `AddXOutboxStore`, `AddXInboxStore`, `AddXAllEventStores`; remove `DynamicallyAccessedMembers(PublicProperties)` on their entity type parameters)
- Modify: `System.Events/Data/EventStore.cs`, `InboxStore.cs`, `OutboxStore.cs` (the same attributes on the classes and on `EventStore.cs`'s two nested stream readers)
- Modify: `System.Events/Data/DataEventDomain.cs`, `DataEventSnapshot.cs`, `DataEventInbox.cs`, `DataEventOutbox.cs` (`[DataRecord]`)
- Modify: `System.Events/EventNameAttribute.cs:29-31` (doc: two types sharing a name are build error `XCT001`)
- Modify: `System.Events/System.Events.csproj` (flowing generator reference)
- Modify: `System.Events.Tests/EventNameTests.cs:70-97`, `System.Events.Tests/System.Events.Tests.csproj` (SQLite package)
- Create: `System.Events.Tests/EventStoresSqliteTests.cs`
- Create: `$W/flow.sh`

**Interfaces:**
- Produces: `DataEventDomain`/`DataEventSnapshot`/`DataEventInbox`/`DataEventOutbox` as data records; `EventStoresSqliteTests.CreateProviderAsync()` fixture used by Task 4 is **not** shared (Task 4 uses fakes).

- [ ] **Step 1: Make it compile (the compile error is the RED)**

Delete `AddXEventTypes` (the `[RequiresUnreferencedCode]` method at `IEventExtensions.cs:96-112` and its XML doc, which contains the unresolvable `CacheTypeResolver.RegisterAssemblies` cref). In `EventNameTests.cs` delete `TwoTypesUnderOneName_FailAtRegistrationRatherThanSilently` and `RegisteringTheSameTypeTwice_IsANoOp` (duplicate names are the generator's `XCT001`, covered in System.Generators.Tests), keep `CollidingA`/`CollidingB` only if another test uses them (else delete them), and add:

```csharp
    [Fact]
    public void Resolver_ResolvesARegisteredName() =>
        Assert.Equal(typeof(PlainEvent), new CacheTypeResolver(new Dictionary<string, Type> { [nameof(PlainEvent)] = typeof(PlainEvent) }).Resolve(nameof(PlainEvent)));
```

In `EventNameAttribute.cs` replace "the type registry keeps whichever was registered first" by "two event types sharing a name fail the build (`XCT001`, Xpandables.Generators)".

Run: `bash $W/green.sh > $W/t1-compile.log 2>&1; tail -8 $W/t1-compile.log`
Expected: `System.Events` compiles. If it now fails on IL/analyzer errors (IL2026/IL2091/IL3050 from Data calls, MSB3277, XDR005 on `Sequence { get; init; }`), fix each at its cause in System.Events — never by editing Data — and ledger a ruling per class of error. The Events tests run and pass (record the count N).

- [ ] **Step 2: Write the failing SQLite store tests**

Add to `System.Events.Tests.csproj`: `<PackageReference Include="Microsoft.Data.Sqlite" Version="10.0.0" />`. Create `System.Events.Tests/EventStoresSqliteTests.cs`:

```csharp
using System.Data;
using System.Events.Data;
using System.Events.Data.Scripts;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>The four stores over SQLite with the built-in [DataRecord] entities.</summary>
public sealed class EventStoresSqliteTests : IDisposable
{
	private readonly string _connectionString = $"Data Source=events-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
	private readonly SqliteConnection _keepAlive;

	public EventStoresSqliteTests()
	{
		_keepAlive = new SqliteConnection(_connectionString);
		_keepAlive.Open();
		using SqliteCommand create = _keepAlive.CreateCommand();
		create.CommandText = new SqliteEventTableScripts().GetCreateAllTablesScript();
		create.ExecuteNonQuery();
	}

	public void Dispose() => _keepAlive.Dispose();

	private ServiceProvider CreateProvider()
	{
		var services = new ServiceCollection();
		services.AddXData(data => data.UseSqlite(_connectionString));
		services.AddSingleton<ICacheTypeResolver>(new CacheTypeResolver(new Dictionary<string, Type>
		{
			[nameof(SqliteDeposited)] = typeof(SqliteDeposited),
			[nameof(SqliteShipped)] = typeof(SqliteShipped),
		}));
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = SqliteEventsJsonContext.Default }));
		services.AddXEventConverterProvider();
		services.AddXEventConverter<DataEventDomain, IDomainEvent, EventConverterDomain>();
		services.AddXEventConverter<DataEventSnapshot, ISnapshotEvent, EventConverterSnapshot>();
		services.AddXEventConverter<DataEventOutbox, IIntegrationEvent, EventConverterOutbox>();
		services.AddXEventConverter<DataEventInbox, IIntegrationEvent, EventConverterInbox>();
		services.AddXEventStore();
		services.AddXOutboxStore();
		services.AddXInboxStore();
		return services.BuildServiceProvider();
	}

	[Fact]
	public async Task EventStore_AppendsAndReadsAStream()
	{
		await using ServiceProvider provider = CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid streamId = Guid.CreateVersion7();

		await store.AppendToStreamAsync(new AppendRequest
		{
			StreamId = streamId,
			Events = [new SqliteDeposited { StreamId = streamId, StreamVersion = 1, Amount = 10m }, new SqliteDeposited { StreamId = streamId, StreamVersion = 2, Amount = 5m }],
			ExpectedVersion = 0,
		});

		List<EnvelopeResult> read = [];
		await foreach (EnvelopeResult envelope in store.ReadStreamAsync(new ReadStreamRequest { StreamId = streamId, FromVersion = 0, MaxCount = 10 }))
		{
			read.Add(envelope);
		}

		Assert.Equal(2, read.Count);
		Assert.Equal(15m, read.Select(envelope => ((SqliteDeposited)envelope.Event).Amount).Sum());
		Assert.Equal(2, await store.GetStreamVersionAsync(streamId));
	}

	[Fact]
	public async Task OutboxStore_EnqueuesDequeuesAndCompletes()
	{
		await using ServiceProvider provider = CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IOutboxStore outbox = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
		var shipped = new SqliteShipped { Reference = "A-1" };

		await outbox.EnqueueAsync([shipped]);
		IReadOnlyList<IIntegrationEvent> dequeued = await outbox.DequeueAsync(maxEvents: 10);
		await outbox.CompleteAsync([new CompletedOutboxEvent(shipped.EventId)]);
		IReadOnlyList<IIntegrationEvent> empty = await outbox.DequeueAsync(maxEvents: 10);

		Assert.Equal("A-1", Assert.IsType<SqliteShipped>(Assert.Single(dequeued)).Reference);
		Assert.Empty(empty);
	}

	[Fact]
	public async Task InboxStore_ReceivesCompletesAndDetectsTheDuplicate()
	{
		await using ServiceProvider provider = CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IInboxStore inbox = scope.ServiceProvider.GetRequiredService<IInboxStore>();
		var shipped = new SqliteShipped { Reference = "B-2" };

		InboxReceiveResult first = await inbox.ReceiveAsync(shipped, "billing");
		await inbox.CompleteAsync(CancellationToken.None, new CompletedInboxEvent(shipped.EventId, "billing"));
		InboxReceiveResult second = await inbox.ReceiveAsync(shipped, "billing");

		Assert.NotEqual(EventStatus.DUPLICATE, first.Status);
		Assert.Equal(EventStatus.DUPLICATE, second.Status);
	}
}

public sealed record SqliteDeposited : DomainEvent
{
	public required decimal Amount { get; init; }
}

public sealed record SqliteShipped : IntegrationEvent
{
	public required string Reference { get; init; }
}

[JsonSerializable(typeof(SqliteDeposited))]
[JsonSerializable(typeof(SqliteShipped))]
internal sealed partial class SqliteEventsJsonContext : JsonSerializerContext;
```

(`CompleteAsync` of the outbox and the other signatures: read `IOutboxStore`/`IInboxStore` first and adjust the calls to the real signatures; ledger any difference.)

- [ ] **Step 3: Run them to verify they fail**

Run: `TESTS=System.Events.Tests/System.Events.Tests.csproj bash $W/green.sh "FullyQualifiedName~EventStoresSqliteTests"`
Expected: the three FAIL with `InvalidOperationException` "… is not a data record" (Data 10.1.0 needs the entity metadata).

- [ ] **Step 4: Flow the generators and mark the entities**

`System.Events.csproj`, in the ItemGroup with the System.Data/System.Net references:

```xml
    <!-- Flows to the applications (package dependency): data records, cache types and consumer registrations are
         generated at compile time, so that Xpandables.Events works under Native AOT. -->
    <ProjectReference Include="..\System.Generators\System.Generators.csproj" OutputItemType="Analyzer" Private="false" PrivateAssets="none" />
```

Add `[DataRecord]` (namespace `System.Data`) above `[Table(...)]` on `DataEventDomain`, `DataEventSnapshot`, `DataEventInbox`, `DataEventOutbox`. Remove the "Expression compilation" `[RequiresDynamicCode]` from `EventStore<,>`, its two nested readers, `InboxStore<>`, `OutboxStore<>` and the `DynamicallyAccessedMembers(PublicProperties)` on their entity type parameters; in `IEventExtensions.cs` remove the same attributes from `AddXEventStore`, `AddXOutboxStore`, `AddXInboxStore` (parameterless and generic overloads) and both attributes from `AddXAllEventStores`. Drop `using System.Diagnostics.CodeAnalysis;` only where nothing else uses it.

- [ ] **Step 5: Run the suites to verify they pass**

Run: `bash $W/green.sh`
Expected: `System.Events: 0 Warning(s) 0 Error(s)`; Events tests `Passed!` N + 3; Generators 154. A generator that now runs in System.Events must emit nothing public there (check `git diff` of nothing — no snapshot exists: grep the build log for `.g.cs` hint names under `System.Events` and ledger what is generated; `DataRecordGenerator` output for the four entities is expected).

- [ ] **Step 6: Verify the package dependency**

Create `$W/flow.sh` as in the System.Handlers re-review, packing `System.Events/System.Events.csproj` and grepping `System.Events/obj/Release/Xpandables.Events.10.1.0.nuspec`.
Run: `bash $W/flow.sh`
Expected: `<dependency id="Xpandables.Generators" version="10.1.0" include="All" />`.

- [ ] **Step 7: Commit**

```bash
git add System.Events System.Events.Tests
git commit -m "Build System.Events on Data/Net 10.1.0: data records, flowing generators (System.Events E1)

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 2: Remove the reflection paths; closed inbox registration

**Files:**
- Modify: `System.Events/DependencyInjection/IEventExtensions.cs` (remove `s_addEventHandlerMethod`, `AddXEventConsumers(assemblies)`, `AddXEventConsumerInboxBehavior()`, `AddXEventConverters(assemblies)`; add `AddXInboxEventConsumer<,>()` and parameterless `AddXEventConverters()`)
- Modify: `System.Events/Domain/Aggregate.cs:34,186-222,266-283`
- Create: `System.Events.Tests/EventsReflectionFreeTests.cs`

**Interfaces:**
- Produces: `public static IServiceCollection AddXInboxEventConsumer<TEvent, TEventConsumer>(this IServiceCollection services) where TEvent : class, IIntegrationEvent where TEventConsumer : class, IEventConsumer<TEvent>, IInboxConsumer` (consumed by Task 3's generated code); `public static IServiceCollection AddXEventConverters(this IServiceCollection services)`.

- [ ] **Step 1: Write the failing tests**

Create `System.Events.Tests/EventsReflectionFreeTests.cs`:

```csharp
using System.Diagnostics.CodeAnalysis;
using System.Events.Domain;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Reflection;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace System.Events.Tests;

public sealed class EventsReflectionFreeTests
{
	[Fact]
	public void Library_HasNoTrimmingOrDynamicCodeRequirement()
	{
		const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

		string[] annotated = [.. typeof(IEvent).Assembly.GetTypes()
			.SelectMany(type => type.GetMethods(All).Cast<MemberInfo>().Concat(type.GetConstructors(All)).Append(type))
			.Where(member => member.IsDefined(typeof(RequiresUnreferencedCodeAttribute)) || member.IsDefined(typeof(RequiresDynamicCodeAttribute)))
			.Select(member => member is Type type ? type.FullName! : $"{member.DeclaringType}.{member.Name}")];

		Assert.Empty(annotated);
	}

	[Fact]
	public void AddXInboxEventConsumer_ResolvesTheInboxBehaviorOverTheConsumer()
	{
		var services = new ServiceCollection();
		services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
		services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
		services.AddSingleton<IInboxStore>(new NoInboxStore());
		services.AddXInboxEventConsumer<InboxProbeEvent, InboxProbeConsumer>();
		using ServiceProvider provider = services.BuildServiceProvider();

		IEventConsumer<InboxProbeEvent> consumer = provider.GetRequiredService<IEventConsumer<InboxProbeEvent>>();

		Assert.IsType<InboxEventConsumerBehavior<InboxProbeEvent, InboxProbeConsumer>>(consumer);
		Assert.Contains(provider.GetServices<IEventConsumerWrapper>(), wrapper => wrapper is EventConsumerWrapper<InboxProbeEvent>);
	}

	[Fact]
	public void Aggregate_AppliesATypedHandler_AndRejectsAnUnhandledEvent()
	{
		var counter = new ProbeCounter();
		Guid id = Guid.CreateVersion7();

		counter.Increment(id);
		counter.Increment(id);

		Assert.Equal(2, counter.Count);
		Assert.Throws<UnauthorizedAccessException>(() => counter.Unhandled(id));
	}
}

public sealed record InboxProbeEvent : IntegrationEvent;

public sealed class InboxProbeConsumer : IEventConsumer<InboxProbeEvent>, IInboxConsumer
{
	public string Consumer => "probe";

	public Task HandleAsync(InboxProbeEvent eventInstance, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public sealed record ProbeCounted : DomainEvent;

public sealed record ProbeIgnored : DomainEvent;

public sealed class ProbeCounter : Aggregate, IAggregateFactory<ProbeCounter>
{
	public ProbeCounter() => On<ProbeCounted>(_ => Count++);

	public int Count { get; private set; }

	public static IAggregate Create(CreateArgs args) => new ProbeCounter();

	public void Increment(Guid id) => AppendEvent(new ProbeCounted { StreamId = id });

	public void Unhandled(Guid id) => AppendEvent(new ProbeIgnored { StreamId = id });
}
```

plus a `NoInboxStore : IInboxStore` in the same file whose members `throw new NotSupportedException()` (the test resolves the behavior, never runs it). Read `IEventConsumer<T>` and `IInboxStore` and match their exact member signatures (`HandleAsync` name/return type, `Create` static member shape of `IAggregateFactory<T>`); ledger any correction.

- [ ] **Step 2: Run them to verify they fail**

Run: `TESTS=System.Events.Tests/System.Events.Tests.csproj bash $W/green.sh "FullyQualifiedName~EventsReflectionFreeTests"`
Expected: build error CS1061/CS0117 `AddXInboxEventConsumer` does not exist (RED by compilation). Temporarily comment the inbox test out, re-run, and see `Library_HasNoTrimmingOrDynamicCodeRequirement` FAIL listing `AddXEventConsumerInboxBehavior`, `AddXEventConsumers`, `AddXEventConverters`; restore the inbox test. The aggregate test passes before and after (it pins `On<TEvent>(Action<TEvent>)` through the rewrite).

- [ ] **Step 3: Implement**

`IEventExtensions.cs`: delete `s_addEventHandlerMethod` (line ~44-45), `AddXEventConsumerInboxBehavior` (with doc), `AddXEventConsumers` (with doc) and `AddXEventConverters(params IEnumerable<Assembly>)` (with doc); add:

```csharp
	/// <summary>
	/// Registers <typeparamref name="TEventConsumer"/> as the consumer of <typeparamref name="TEvent"/>, wrapped in
	/// <see cref="InboxEventConsumerBehavior{TEvent, TEventConsumer}"/> so that each event is handled once per consumer
	/// through the <see cref="IInboxStore"/> (Native AOT safe).
	/// </summary>
	/// <typeparam name="TEvent">The integration event type.</typeparam>
	/// <typeparam name="TEventConsumer">The consumer type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXInboxEventConsumer<TEvent, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEventConsumer>(this IServiceCollection services)
		where TEvent : class, IIntegrationEvent
		where TEventConsumer : class, IEventConsumer<TEvent>, IInboxConsumer
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddTransient<TEventConsumer>();
		services.Add(ServiceDescriptor.Transient<IEventConsumer<TEvent>, InboxEventConsumerBehavior<TEvent, TEventConsumer>>());
		return services.AddXEventConsumerWrapper<TEvent>();
	}

	/// <summary>Registers the four built-in event converters (domain, snapshot, outbox, inbox).</summary>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXEventConverters(this IServiceCollection services) =>
		services
			.AddXEventConverter<DataEventDomain, IDomainEvent, EventConverterDomain>()
			.AddXEventConverter<DataEventSnapshot, ISnapshotEvent, EventConverterSnapshot>()
			.AddXEventConverter<DataEventOutbox, IIntegrationEvent, EventConverterOutbox>()
			.AddXEventConverter<DataEventInbox, IIntegrationEvent, EventConverterInbox>();
```

(Read the existing four converter class declarations and use their exact `IEventConverter<,>` arguments.) `Aggregate.cs`:

```csharp
	private readonly Dictionary<Type, Action<IDomainEvent>> _eventHandlers = [];

	protected void On<TEvent>(Action<TEvent> handler)
		where TEvent : notnull, IDomainEvent
	{
		ArgumentNullException.ThrowIfNull(handler);
		_ = _eventHandlers.TryAdd(typeof(TEvent), @event => handler((TEvent)@event));
	}
```

delete `On<TEvent>(Delegate)` and `On(Type, Delegate)`, and in `Mutate` replace `out Delegate? handler` / `handler.DynamicInvoke(@event)` by `out Action<IDomainEvent>? handler` / `handler(@event)`. Remove `using System.Reflection;` where now unused.

- [ ] **Step 4: Run the suites to verify they pass**

Run: `bash $W/green.sh`
Expected: `System.Events: 0 Warning(s) 0 Error(s)`; Events tests all pass (N + 3 + 3); Generators 154.

- [ ] **Step 5: Commit**

```bash
git add System.Events System.Events.Tests
git commit -m "Remove the reflection paths of System.Events; closed inbox consumer registration (System.Events E1)

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 3: Generated consumer registration

**Files:**
- Modify: `System.Generators/Shared/Identifiers.cs` (add `Assembly(string)` — the sanitizer moved from `HandlerSourceGenerator.Emitter.Sanitize`, which then calls it)
- Create: `System.Generators/EventConsumerRegistrationGenerator.cs`
- Modify: `System.Generators.Tests/System.Generators.Tests.csproj` (ProjectReference to System.Events)
- Create: `System.Generators.Tests/EventConsumerRegistrationGeneratorTests.cs`
- Modify: `System.Events.Tests/System.Events.Tests.csproj` (analyzer reference), `System.Events.Tests/EventsReflectionFreeTests.cs` (generated registration test)

**Interfaces:**
- Consumes: `AddXInboxEventConsumer<TEvent, TEventConsumer>(IServiceCollection)` and `AddXEventConsumer<TEvent, TEventConsumer>(IServiceCollection, Func<IServiceProvider, TEventConsumer>? factory)` (Task 2, `Microsoft.Extensions.DependencyInjection.IEventExtensions`).
- Produces: `System.Events.Generated.{Assembly}EventConsumerRegistrations.AddX{Assembly}EventConsumers(this IServiceCollection services)`; diagnostics `XEC001` (inaccessible consumer, warning), `XEC002` (open consumer matching no event, warning).

- [ ] **Step 1: Write the failing generator tests**

Add `<ProjectReference Include="..\System.Events\System.Events.csproj" />` to `System.Generators.Tests.csproj`. Create `System.Generators.Tests/EventConsumerRegistrationGeneratorTests.cs` with a `Run(source, assemblyName, params MetadataReference[] references)` helper identical to `HandlerSourceGeneratorTests.Run`/`Compile`/`GetReferences` but creating `new EventConsumerRegistrationGenerator()` and adding `typeof(System.Events.IEvent).Assembly.Location` to the references; and the tests:

```csharp
	private const string Usings = """
		using System;
		using System.Events;
		using System.Events.DomainEvents;
		using System.Events.IntegrationEvents;
		using System.Threading;
		using System.Threading.Tasks;

		""";

	private const string Shapes = Usings + """
		namespace Shop;

		public sealed record Paid : IntegrationEvent;
		public sealed record Placed : DomainEvent;

		public sealed class PaidConsumer : IEventConsumer<Paid>
		{
			public Task HandleAsync(Paid eventInstance, CancellationToken cancellationToken = default) => Task.CompletedTask;
		}

		public sealed class Billing : IEventConsumer<Paid>, IEventConsumer<Placed>, IInboxConsumer
		{
			public string Consumer => "billing";
			public Task HandleAsync(Paid eventInstance, CancellationToken cancellationToken = default) => Task.CompletedTask;
			public Task HandleAsync(Placed eventInstance, CancellationToken cancellationToken = default) => Task.CompletedTask;
		}
		""";

	[Fact]
	public void ClosedConsumers_OneRegistrationPerInterface_AndCompile()
	{
		GeneratorRun run = Run(Shapes, "Shop.Orders");

		Assert.Empty(run.Errors);
		Assert.Empty(run.Warnings);
		Assert.Equal("ShopOrdersEventConsumerRegistrations.g.cs", run.HintName);
		Assert.Contains("AddXEventConsumer<global::Shop.Paid, global::Shop.PaidConsumer>(services, null)", run.Output);
		Assert.Contains("AddXEventConsumer<global::Shop.Placed, global::Shop.Billing>(services, null)", run.Output);
	}

	[Fact]
	public void InboxConsumer_WrapsOnlyIntegrationEvents()
	{
		GeneratorRun run = Run(Shapes, "Shop.Orders");

		Assert.Contains("AddXInboxEventConsumer<global::Shop.Paid, global::Shop.Billing>(services)", run.Output);
		Assert.DoesNotContain("AddXInboxEventConsumer<global::Shop.Placed", run.Output);
		Assert.DoesNotContain("AddXEventConsumer<global::Shop.Paid, global::Shop.Billing>", run.Output);
	}

	[Fact]
	public void OpenConsumer_IsClosedOverTheMatchingEvents()
	{
		GeneratorRun run = Run(Shapes + """

			public sealed class Audit<TEvent> : IEventConsumer<TEvent> where TEvent : class, IIntegrationEvent
			{
				public Task HandleAsync(TEvent eventInstance, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""", "Shop.Orders");

		Assert.Empty(run.Errors);
		Assert.Contains("AddXEventConsumer<global::Shop.Paid, global::Shop.Audit<global::Shop.Paid>>(services, null)", run.Output);
		Assert.DoesNotContain("Audit<global::Shop.Placed>", run.Output);
	}

	[Fact]
	public void OpenConsumer_MatchingNothing_ReportsXEC002()
	{
		GeneratorRun run = Run(Shapes + """

			public interface ITenantEvent : IEvent;
			public sealed class Tenancy<TEvent> : IEventConsumer<TEvent> where TEvent : class, ITenantEvent
			{
				public Task HandleAsync(TEvent eventInstance, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""", "Shop.Orders");

		Assert.Contains(run.Result.Diagnostics, diagnostic => diagnostic.Id == "XEC002");
		Assert.DoesNotContain("Tenancy", run.Output);
	}

	[Fact]
	public void InaccessibleConsumer_ReportsXEC001()
	{
		GeneratorRun run = Run(Shapes + """

			public static class Holder
			{
				private sealed class Hidden : IEventConsumer<Paid>
				{
					public Task HandleAsync(Paid eventInstance, CancellationToken cancellationToken = default) => Task.CompletedTask;
				}
			}
			""", "Shop.Orders");

		Assert.Contains(run.Result.Diagnostics, diagnostic => diagnostic.Id == "XEC001");
		Assert.DoesNotContain("Hidden", run.Output);
	}

	[Fact]
	public void TwoAssemblies_GetTheirOwnRegistration()
	{
		MetadataReference library = Run(Shapes, "Shop.Billing").Reference;
		GeneratorRun app = Run(Usings + """
			namespace App;
			public sealed record Shipped : IntegrationEvent;
			public sealed class ShippedConsumer : IEventConsumer<Shipped>
			{
				public Task HandleAsync(Shipped eventInstance, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			public static class Startup
			{
				public static void Configure(Microsoft.Extensions.DependencyInjection.IServiceCollection services)
				{
					System.Events.Generated.ShopBillingEventConsumerRegistrations.AddXShopBillingEventConsumers(services);
					System.Events.Generated.AppEventConsumerRegistrations.AddXAppEventConsumers(services);
				}
			}
			""", "App", library);

		Assert.Empty(app.Errors);
	}

	[Fact]
	public void WithoutTheContracts_GeneratesNothing()
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			"NoEvents",
			[CSharpSyntaxTree.ParseText("namespace Other { public interface IEventConsumer<T> { } public sealed class C : IEventConsumer<int> { } }")],
			[MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

		GeneratorRunResult result = CSharpGeneratorDriver.Create(new EventConsumerRegistrationGenerator())
			.RunGenerators(compilation).GetRunResult().Results[0];

		Assert.Empty(result.GeneratedSources);
		Assert.Empty(result.Diagnostics);
	}

	[Fact]
	public void ContractsAssembly_GetsNothing()
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			"Contracts",
			[CSharpSyntaxTree.ParseText("""
				using System.Threading;
				using System.Threading.Tasks;
				namespace System.Events
				{
					public interface IEvent { }
					public interface IEventConsumer<TEvent> where TEvent : class, IEvent
					{
						Task HandleAsync(TEvent eventInstance, CancellationToken cancellationToken = default);
					}
					public sealed class Ping : IEvent { }
					public sealed class PingConsumer : IEventConsumer<Ping>
					{
						public Task HandleAsync(Ping eventInstance, CancellationToken cancellationToken = default) => Task.CompletedTask;
					}
				}
				""")],
			[MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

		GeneratorRunResult result = CSharpGeneratorDriver.Create(new EventConsumerRegistrationGenerator())
			.RunGenerators(compilation).GetRunResult().Results[0];

		Assert.Empty(result.GeneratedSources);
		Assert.Empty(result.Diagnostics);
	}
```

`GeneratorRun` is the record of `HandlerSourceGeneratorTests` plus `public IReadOnlyList<Diagnostic> Warnings => [.. Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning)];`. Match the event contracts to the real `IEventConsumer<T>` signature (read `System.Events/IEventConsumer.cs`; adjust `HandleAsync` in every fixture).

- [ ] **Step 2: Run them to verify they fail**

Run: `TESTS=System.Generators.Tests/System.Generators.Tests.csproj bash $W/green.sh "FullyQualifiedName~EventConsumerRegistrationGenerator"`
Expected: build error CS0246 `EventConsumerRegistrationGenerator` not found.

- [ ] **Step 3: Move the assembly-name sanitizer**

Move the body of `HandlerSourceGenerator.Emitter.Sanitize(string assemblyName)` into `System.Generators/Shared/Identifiers.cs` as `public static string Assembly(string assemblyName)` (same doc); `Sanitize` becomes `=> Identifiers.Assembly(assemblyName)` or its callers call `Identifiers.Assembly` directly (then delete `Sanitize`). `HandlerSourceGeneratorTests.AssemblyName_IsSanitized` must keep passing.

- [ ] **Step 4: Write the generator**

Create `System.Generators/EventConsumerRegistrationGenerator.cs`:

```csharp
using System.Collections.Immutable;
using System.Generators;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace System.Events;

/// <summary>
/// Generates, for an assembly that declares event consumers, one registration method
/// <c>System.Events.Generated.{Assembly}EventConsumerRegistrations.AddX{Assembly}EventConsumers(IServiceCollection)</c>
/// that registers every consumer with closed types, so that event consumption works under Native AOT.
/// </summary>
/// <remarks>
/// <para>Each accessible, non-abstract class implementing <c>IEventConsumer&lt;TEvent&gt;</c> is registered once per
/// implemented interface: through <c>AddXInboxEventConsumer&lt;TEvent, TConsumer&gt;()</c> when <c>TEvent</c> is an
/// integration event and the class implements <c>IInboxConsumer</c>, else through
/// <c>AddXEventConsumer&lt;TEvent, TConsumer&gt;()</c>. A generic consumer whose only type parameter is the event is closed
/// over every concrete, accessible event type of the assembly that satisfies its constraints.</para>
/// <para>Nothing is generated without the <c>System.Events</c> contracts, nor in the assembly that declares them.</para>
/// </remarks>
[Generator]
public sealed class EventConsumerRegistrationGenerator : IIncrementalGenerator
{
	/// <summary>The tracking name of the step that turns one type declaration into its model.</summary>
	internal const string TypesStep = "EventConsumerTypes";

	private const string ConsumerMetadataName = "System.Events.IEventConsumer`1";
	private const string EventMetadataName = "System.Events.IEvent";
	private const string IntegrationEventMetadataName = "System.Events.IntegrationEvents.IIntegrationEvent";
	private const string InboxConsumerMetadataName = "System.Events.IntegrationEvents.IInboxConsumer";
	private const string Extensions = "global::Microsoft.Extensions.DependencyInjection.IEventExtensions";
	private const string ServiceCollection = "global::Microsoft.Extensions.DependencyInjection.IServiceCollection";

	private static readonly SymbolDisplayFormat NameFormat = SymbolDisplayFormat.FullyQualifiedFormat;
	private static readonly SymbolDisplayFormat DefinitionFormat =
		SymbolDisplayFormat.FullyQualifiedFormat.WithGenericsOptions(SymbolDisplayGenericsOptions.None);

	private static readonly DiagnosticDescriptor InaccessibleConsumer = new(
		"XEC001",
		"Event consumer not accessible from generated code",
		"'{0}' is not accessible from the generated registration and is not registered; make it internal or public",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor UnmatchedOpenConsumer = new(
		"XEC002",
		"Open-generic event consumer matches no event",
		"'{0}' is not registered: no event of this assembly satisfies its constraints, or its type parameters are not just the event",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<TypeModel> types = context.SyntaxProvider
			.CreateSyntaxProvider(
				static (node, _) => node is ClassDeclarationSyntax { BaseList: not null }
					or RecordDeclarationSyntax { BaseList: not null, ClassOrStructKeyword.RawKind: not (int)SyntaxKind.StructKeyword },
				static (syntax, cancellationToken) => Parse(syntax, cancellationToken))
			.Where(static model => model is not null)
			.Select(static (model, _) => model!)
			.WithTrackingName(TypesStep);

		IncrementalValueProvider<string> assemblyName = context.CompilationProvider
			.Select(static (compilation, _) => compilation.AssemblyName ?? "Assembly");

		context.RegisterSourceOutput(
			types.Collect().Combine(assemblyName),
			static (sourceContext, input) => Emit(sourceContext, input.Right, input.Left));
	}

	private static TypeModel? Parse(GeneratorSyntaxContext context, CancellationToken cancellationToken)
	{
		Compilation compilation = context.SemanticModel.Compilation;

		// Without the contracts (Xpandables.Events not referenced) nothing is a consumer; the assembly that declares
		// them registers nothing.
		if (compilation.GetTypeByMetadataName(ConsumerMetadataName) is not { } consumerContract
			|| SymbolEqualityComparer.Default.Equals(consumerContract.ContainingAssembly, compilation.Assembly))
		{
			return null;
		}

		if (context.SemanticModel.GetDeclaredSymbol(context.Node, cancellationToken) is not INamedTypeSymbol { TypeKind: TypeKind.Class, IsAbstract: false, IsStatic: false } type)
		{
			return null;
		}

		// A partial type is parsed once, from its first declaration with a base list.
		ImmutableArray<SyntaxReference> declarations = type.DeclaringSyntaxReferences;
		if (declarations.Length > 1
			&& declarations.Select(declaration => declaration.GetSyntax(cancellationToken)).First(node => node is TypeDeclarationSyntax { BaseList: not null }) != context.Node)
		{
			return null;
		}

		INamedTypeSymbol? eventContract = compilation.GetTypeByMetadataName(EventMetadataName);
		INamedTypeSymbol? integrationContract = compilation.GetTypeByMetadataName(IntegrationEventMetadataName);
		INamedTypeSymbol? inboxContract = compilation.GetTypeByMetadataName(InboxConsumerMetadataName);
		bool accessible = IsAccessible(type);
		LocationInfo? location = LocationInfo.From(type.Locations.FirstOrDefault());

		EventModel? @event = eventContract is not null && accessible && !type.IsGenericType && Implements(type, eventContract)
			? new EventModel(
				type.ToDisplayString(NameFormat),
				Supertypes(type).ToEquatableArray(),
				type.InstanceConstructors.Any(constructor => constructor.Parameters.IsEmpty && constructor.DeclaredAccessibility == Accessibility.Public),
				integrationContract is not null && Implements(type, integrationContract))
			: null;

		INamedTypeSymbol[] consumed = [.. type.AllInterfaces.Where(contract => SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, consumerContract))];
		if (consumed.Length == 0)
		{
			return @event is null ? null : new TypeModel(@event, null, null);
		}

		string name = type.ToDisplayString(NameFormat);
		if (!accessible)
		{
			return new TypeModel(@event, null, DiagnosticInfo.Create(InaccessibleConsumer, type.Locations.FirstOrDefault(), name));
		}

		bool inbox = inboxContract is not null && Implements(type, inboxContract);

		if (type.TypeParameters.Length > 0)
		{
			// Only C<TEvent> : IEventConsumer<TEvent> can be closed by the generator.
			if (type.TypeParameters.Length != 1
				|| consumed.Length != 1
				|| !SymbolEqualityComparer.Default.Equals(consumed[0].TypeArguments[0], type.TypeParameters[0]))
			{
				return new TypeModel(@event, null, DiagnosticInfo.Create(UnmatchedOpenConsumer, type.Locations.FirstOrDefault(), name));
			}

			ITypeParameterSymbol parameter = type.TypeParameters[0];
			var open = new OpenConsumer(
				type.ToDisplayString(DefinitionFormat),
				parameter.ConstraintTypes.Select(constraint => constraint.ToDisplayString(NameFormat)).ToEquatableArray(),
				parameter.HasConstructorConstraint,
				parameter.HasValueTypeConstraint);
			return new TypeModel(@event, new ConsumerModel(name, inbox, EquatableArray<ConsumedEvent>.Empty, open, location), null);
		}

		ConsumedEvent[] events = [.. consumed.Select(contract => new ConsumedEvent(
			contract.TypeArguments[0].ToDisplayString(NameFormat),
			integrationContract is not null && Implements(contract.TypeArguments[0], integrationContract)))];

		return new TypeModel(@event, new ConsumerModel(name, inbox, events.ToEquatableArray(), null, location), null);
	}

	private static void Emit(SourceProductionContext context, string assemblyName, ImmutableArray<TypeModel> types)
	{
		var registrations = new SortedSet<string>(StringComparer.Ordinal);
		EventModel[] events = [.. types.Select(type => type.Event).OfType<EventModel>().OrderBy(@event => @event.Name, StringComparer.Ordinal)];

		foreach (TypeModel type in types)
		{
			if (type.Diagnostic is { } diagnostic)
			{
				context.ReportDiagnostic(diagnostic.ToDiagnostic());
			}

			if (type.Consumer is not { } consumer)
			{
				continue;
			}

			if (consumer.Open is { } open)
			{
				int closed = 0;
				foreach (EventModel @event in events.Where(@event => Satisfies(@event, open)))
				{
					_ = registrations.Add(Registration(@event.Name, $"{open.Definition}<{@event.Name}>", consumer.IsInbox && @event.IsIntegration));
					closed++;
				}

				if (closed == 0)
				{
					context.ReportDiagnostic(Diagnostic.Create(UnmatchedOpenConsumer, consumer.Location?.ToLocation() ?? Location.None, consumer.Name));
				}

				continue;
			}

			foreach (ConsumedEvent @event in consumer.Events.Items)
			{
				_ = registrations.Add(Registration(@event.Name, consumer.Name, consumer.IsInbox && @event.IsIntegration));
			}
		}

		if (registrations.Count == 0)
		{
			return;
		}

		string name = Identifiers.Assembly(assemblyName);
		string version = typeof(EventConsumerRegistrationGenerator).Assembly.GetName().Version?.ToString() ?? "1.0.0.0";
		var source = new StringBuilder()
			.AppendLine("// <auto-generated/>")
			.AppendLine("#nullable enable")
			.AppendLine()
			.AppendLine("namespace System.Events.Generated")
			.AppendLine("{")
			.AppendLine($"\t/// <summary>Registers the event consumers of the assembly <c>{assemblyName}</c> with closed types.</summary>")
			.AppendLine($"\t[global::System.CodeDom.Compiler.GeneratedCode(\"Xpandables.Generators.EventConsumerRegistrationGenerator\", \"{version}\")]")
			.AppendLine($"\tpublic static class {name}EventConsumerRegistrations")
			.AppendLine("\t{")
			.AppendLine($"\t\t/// <summary>Registers every event consumer of the assembly <c>{assemblyName}</c>; inbox consumers of integration events are wrapped in the inbox behavior.</summary>")
			.AppendLine("\t\t/// <param name=\"services\">The service collection.</param>")
			.AppendLine("\t\t/// <returns>The service collection for chaining.</returns>")
			.AppendLine($"\t\tpublic static {ServiceCollection} AddX{name}EventConsumers(this {ServiceCollection} services)")
			.AppendLine("\t\t{")
			.AppendLine("\t\t\tglobal::System.ArgumentNullException.ThrowIfNull(services);");

		foreach (string registration in registrations)
		{
			source.AppendLine($"\t\t\t{registration}");
		}

		source
			.AppendLine("\t\t\treturn services;")
			.AppendLine("\t\t}")
			.AppendLine("\t}")
			.AppendLine("}");

		context.AddSource($"{name}EventConsumerRegistrations.g.cs", source.ToString());
	}

	private static string Registration(string @event, string consumer, bool inbox) =>
		inbox
			? $"{Extensions}.AddXInboxEventConsumer<{@event}, {consumer}>(services);"
			: $"{Extensions}.AddXEventConsumer<{@event}, {consumer}>(services, null);";

	private static bool Satisfies(EventModel @event, OpenConsumer open) =>
		!open.RequiresStruct
		&& (!open.RequiresNew || @event.HasPublicParameterlessConstructor)
		&& open.Constraints.Items.All(constraint => @event.Supertypes.Items.Contains(constraint));

	private static IEnumerable<string> Supertypes(INamedTypeSymbol type)
	{
		for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
		{
			yield return current.ToDisplayString(NameFormat);
		}

		foreach (INamedTypeSymbol contract in type.AllInterfaces)
		{
			yield return contract.ToDisplayString(NameFormat);
		}
	}

	private static bool Implements(ITypeSymbol type, INamedTypeSymbol contract) =>
		type.AllInterfaces.Contains(contract, SymbolEqualityComparer.Default);

	private static bool IsAccessible(INamedTypeSymbol type)
	{
		for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
		{
			if (current.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal))
			{
				return false;
			}
		}

		return true;
	}

	private sealed record TypeModel(EventModel? Event, ConsumerModel? Consumer, DiagnosticInfo? Diagnostic);

	private sealed record EventModel(string Name, EquatableArray<string> Supertypes, bool HasPublicParameterlessConstructor, bool IsIntegration);

	private sealed record ConsumerModel(string Name, bool IsInbox, EquatableArray<ConsumedEvent> Events, OpenConsumer? Open, LocationInfo? Location);

	private sealed record ConsumedEvent(string Name, bool IsIntegration);

	private sealed record OpenConsumer(string Definition, EquatableArray<string> Constraints, bool RequiresNew, bool RequiresStruct);
}
```

Adapt to the shared helpers' real API (`EquatableArray<T>.Empty` may be `default`; `.Items` may be named differently) — read `System.Generators/Shared/EquatableArray.cs` first. The generator must build with 0 warnings under the project's analyzers (RS1035 bans nothing used here; `StringBuilder.AppendLine` with interpolation may need `CultureInfo.InvariantCulture` for CA1305 — follow what `HandlerSourceGenerator.Emitter` does).

- [ ] **Step 5: Run the generator tests to verify they pass**

Run: `TESTS=System.Generators.Tests/System.Generators.Tests.csproj bash $W/green.sh "FullyQualifiedName~EventConsumerRegistrationGenerator|FullyQualifiedName~HandlerSourceGenerator"`
Expected: PASS (the 8 new tests and every handler generator test).

- [ ] **Step 6: The generated registration in System.Events.Tests**

Add to `System.Events.Tests.csproj`: `<ProjectReference Include="..\System.Generators\System.Generators.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />`. If the build now fails with `XCT001` (two test events sharing a name: `TestEvent`, `TestIntegrationEvent`, `SchedulerTestEvent` are declared more than once), give the duplicates distinct names in their test files (test-only rename) and ledger it. Add to `EventsReflectionFreeTests`:

```csharp
	[Fact]
	public void GeneratedRegistration_RegistersTheAssemblyConsumers_AndWrapsTheInboxOnes()
	{
		var services = new ServiceCollection();

		services.AddXSystemEventsTestsEventConsumers();

		Assert.Contains(services, descriptor =>
			descriptor.ServiceType == typeof(IEventConsumer<InboxProbeEvent>)
			&& descriptor.ImplementationType == typeof(InboxEventConsumerBehavior<InboxProbeEvent, InboxProbeConsumer>));
		Assert.DoesNotContain(services, descriptor => descriptor.ServiceType.ContainsGenericParameters);
	}
```

(`using System.Events.Generated;`). Run: `bash $W/green.sh`
Expected: 0 warnings for both libraries; Generators 162; Events all pass (the new test included).

- [ ] **Step 7: Commit**

```bash
git add System.Generators System.Generators.Tests System.Events.Tests
git commit -m "Generate the event consumer registrations (System.Events E1)

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 4: AggregateStore — uncancellable rollback, no signal inside an outer transaction

**Files:**
- Modify: `System.Events/Domain/AggregateStore.cs` (both `AppendAsync` overloads: rollback token, signal condition)
- Create: `System.Events.Tests/AggregateStoreTransactionTests.cs`

- [ ] **Step 1: Write the failing tests**

Create `System.Events.Tests/AggregateStoreTransactionTests.cs` with fakes: `RecordingTransaction : IDataTransaction` (records the token passed to `RollbackAsync`, `IsCommitted`/`IsRolledBack`, throws `OperationCanceledException` from `RollbackAsync` when that token is cancelled, like ADO.NET); `FakeUnitOfWork(bool active) : IDataUnitOfWork` (`HasActiveTransaction => active`, `BeginTransactionAsync` returns a new `RecordingTransaction` kept in `Last`, other members throw `NotSupportedException`); `FakeEventStore : IEventStore` (`AppendToStreamAsync` throws `OperationCanceledException` when its token is cancelled, else returns `AppendResult.Create(...)` as the in-memory store in `EventSourcingIntegrationTests` does; the other members throw `NotSupportedException`); `CountingTrigger : IEventSchedulerTrigger` (counts `Signal()`); `ListOutbox : IOutboxStore` (records enqueued events); `NoPublisher : IEventPublisher` (completes); `IdentityEnricher : IDomainEventEnricher` (returns the event). Build the store with `new AggregateStore<ProbeCounter>(eventStore, enricher, Options.Create(new SnapshotOptions()), outbox, publisher, unitOfWork, new PendingIntegrationEvents(), trigger)` (`ProbeCounter` from Task 2). Tests:

```csharp
	[Fact]
	public async Task AppendAsync_WhenCancelled_RollsBackWithoutTheCallerToken()
	{
		var unitOfWork = new FakeUnitOfWork(active: false);
		AggregateStore<ProbeCounter> store = Create(unitOfWork, new CountingTrigger(), new ListOutbox());
		var counter = new ProbeCounter();
		counter.Increment(Guid.CreateVersion7());
		using var cancellation = new CancellationTokenSource();
		await cancellation.CancelAsync();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.AppendAsync(counter, cancellation.Token));

		Assert.True(unitOfWork.Last!.IsRolledBack);
		Assert.False(unitOfWork.Last.RollbackToken.CanBeCanceled);
	}

	[Fact]
	public async Task AppendAsync_InsideAnActiveTransaction_DoesNotSignal()
	{
		var trigger = new CountingTrigger();
		var outbox = new ListOutbox();
		AggregateStore<ProbeCounter> store = Create(new FakeUnitOfWork(active: true), trigger, outbox);
		var counter = new ProbeCounter();
		counter.Increment(Guid.CreateVersion7());

		await store.AppendAsync(counter, [new InboxProbeEvent()]);

		Assert.Equal(0, trigger.Signals);
		Assert.Single(outbox.Enqueued);
	}

	[Fact]
	public async Task AppendAsync_OutsideATransaction_Signals()
	{
		var trigger = new CountingTrigger();
		AggregateStore<ProbeCounter> store = Create(new FakeUnitOfWork(active: false), trigger, new ListOutbox());
		var counter = new ProbeCounter();
		counter.Increment(Guid.CreateVersion7());

		await store.AppendAsync(counter, [new InboxProbeEvent()]);

		Assert.Equal(1, trigger.Signals);
	}
```

Read `IDataTransaction`, `IEventStore`, `IOutboxStore`, `IEventPublisher`, `IDomainEventEnricher`, `IEventSchedulerTrigger` and implement every member of each fake exactly.

- [ ] **Step 2: Run them to verify they fail**

Run: `TESTS=System.Events.Tests/System.Events.Tests.csproj bash $W/green.sh "FullyQualifiedName~AggregateStoreTransactionTests"`
Expected: `AppendAsync_WhenCancelled_RollsBackWithoutTheCallerToken` FAILS (the rollback receives the cancelled token and throws, `IsRolledBack` false); `AppendAsync_InsideAnActiveTransaction_DoesNotSignal` FAILS (`Signals` 1); `AppendAsync_OutsideATransaction_Signals` passes.

- [ ] **Step 3: Implement**

In both `AppendAsync` overloads of `AggregateStore.cs`: before `BeginTransactionAsync`, `bool joined = _unitOfWork.HasActiveTransaction;`; replace `.RollbackAsync(cancellationToken)` by `.RollbackAsync(CancellationToken.None)` with the comment `// A cancelled operation must still roll back.`; guard each `_schedulerTrigger.Signal();` with `!joined` (keeping the existing `pendingIntegrationEventsList.Count > 0` condition where present) and the comment `// Inside an outer transaction the rows become visible when its owner commits: the next poll delivers them.`

- [ ] **Step 4: Run the suites**

Run: `bash $W/green.sh`
Expected: 0 warnings; Generators 162; Events all pass.

- [ ] **Step 5: Commit**

```bash
git add System.Events System.Events.Tests
git commit -m "Roll back uncancellably and do not signal inside an outer transaction (System.Events E1)

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 5: Documentation, pending adjustments, backlog

**Files:**
- Modify: `System.Events/README.md` (around lines 215-285: consumers, inbox, event types), `System.Generators/README.md` (generator list, diagnostics), `BREAKING-CHANGES.md`, `MIGRATION.md`, `CHANGELOG.md`, `docs/superpowers/pending-adjustments.md`
- Create: `docs/superpowers/backlog/2026-09-29-system-events-e2.md`

- [ ] **Step 1: System.Events README.** Replace `services.AddXEventConsumerInboxBehavior();` and the `AddXEventConsumers(assemblies)` text/table row by the generated `services.AddXMyAppEventConsumers();` (inbox consumers of integration events are wrapped automatically) and `AddXInboxEventConsumer<TEvent, TConsumer>()` for hand registration; `AddXEventTypes` → `services.AddXCacheTypesGenerated()`; `AddXEventConverters(assemblies)` → `AddXEventConverters()`; add a "Native AOT" section: Xpandables.Events brings Xpandables.Generators; the built-in entities are data records; a custom entity given to `AddXEventStore<TDomain, TSnapshot>()`, `AddXOutboxStore<T>()`, `AddXInboxStore<T>()` must be `[DataRecord]`; aggregates register handlers with `On<TEvent>(Action<TEvent>)`.

- [ ] **Step 2: System.Generators README.** Add a bullet: **EventConsumerRegistrationGenerator** writes `{Assembly}EventConsumerRegistrations.AddX{Assembly}EventConsumers()` (closed consumers, inbox wrapping, open consumers closed over the assembly's events); diagnostics `XEC001` (inaccessible consumer, warning), `XEC002` (open consumer matching no event, warning); "Xpandables.Events depends on this package".

- [ ] **Step 3: BREAKING-CHANGES `## 10.1.0`**, a section `### Reflection paths removed; consumers registered by generation (Xpandables.Events)` listing `AddXEventTypes(assemblies)`, `AddXEventConsumers(assemblies)`, `AddXEventConsumerInboxBehavior()`, `AddXEventConverters(assemblies)` (→ `AddXEventConverters()`), `Aggregate.On<TEvent>(Delegate)`, `Aggregate.On(Type, Delegate)`, with **Why** (reflection; no reflection path in the library) and **Migration**; a section `### AggregateStore: rollback is not cancellable; no scheduler signal inside an outer transaction (Xpandables.Events)` (the next poll delivers the enqueued integration events; before, the early signal found nothing either). MIGRATION: a `## Migrating to Xpandables.Events 10.1.0` table with the same rows and a before/after block:

```csharp
// before
services.AddXEventTypes(typeof(OrderPlaced).Assembly);
services.AddXEventConsumers(typeof(OrderPlacedConsumer).Assembly);
services.AddXEventConsumerInboxBehavior();

// after (the generators come with Xpandables.Events)
services.AddXCacheTypesGenerated();
services.AddXMyAppEventConsumers();
```

CHANGELOG, above `### Xpandables.Handlers — generators re-review`:

```markdown
### Xpandables.Events — E1

- **Fixed** builds on Xpandables.Net and Xpandables.Data 10.1.0: the event entities are data records; no member requires unreferenced or dynamic code.
- **Changed** Xpandables.Events depends on Xpandables.Generators; `AddX{Assembly}EventConsumers()` is generated (inbox consumers wrapped); new `AddXInboxEventConsumer<TEvent, TConsumer>()`.
- **Removed** `AddXEventTypes`, `AddXEventConsumers`, `AddXEventConsumerInboxBehavior`, `AddXEventConverters(assemblies)` (now parameterless), `Aggregate.On<TEvent>(Delegate)`, `Aggregate.On(Type, Delegate)`.
- **Fixed** `AggregateStore` rolls back a cancelled append; inside an outer transaction it no longer signals the scheduler early.
- **Added** (Xpandables.Generators) `EventConsumerRegistrationGenerator` (`XEC001`, `XEC002`).
```

- [ ] **Step 4: pending-adjustments.** Append **Fixed in the System.Events review E1 (2026-09-29).** to every System.Events / System.Events.Tests row (lines 12, 15-19, 32, 35, 39, 40, 45 in the current file — re-read them); for the `Aggregate.cs:280` row write **Confirmed in E1: 403 is intended (an event the aggregate does not accept is "not allowed").**; for row 32 (Data D1 annotations) note "superseded by the D3a row: data records, annotations removed". Add a row:

```markdown
| System.Data | System.Data/IDataTransaction.cs, System.Data/DataTransactionParticipant.cs | A participant (a transaction joined to an outer one) cannot act after the outer commit: Xpandables.Events' `AggregateStore` skips its scheduler signal inside an outer transaction, so enqueued integration events wait for the next poll | Expose a public post-commit hook (e.g. `IDataTransaction.OnCommitted(Action)` running after the outermost commit) so a participant can signal once the rows are visible |
```

- [ ] **Step 5: Backlog.** Create `docs/superpowers/backlog/2026-09-29-system-events-e2.md`:

```markdown
# System.Events review E2 — full review (backlog)

Recorded 2026-09-29 when the owner split the System.Events review: E1 (build on 10.1.0, generators rule) is done;
E2 is the full review, to schedule.

- Correctness: HostedScheduler/Scheduler (retry, backoff, claim/visibility timeouts, concurrency), EventPublisherSubscriber,
  CompositeEventPublisher, EventBusPublisher, InboxEventConsumerBehavior failure paths, snapshot policy.
- Performance: the stores' queries and allocations, the scheduler loop, the converters' JSON path.
- Duplication: EventConverterDomain/Outbox/Snapshot/Inbox are near-identical; the four store registration families.
- Carry-over from E1: its deferred minors (see its ledger) and the System.Data post-commit hook row.
```

- [ ] **Step 5b: Check nothing still names the removed members outside history docs**

Run: `grep -rn "AddXEventTypes\|AddXEventConsumers\b\|AddXEventConsumerInboxBehavior\|RegisterAssemblies\|DynamicInvoke" --include=*.cs --include=*.md . | grep -v "/obj/\|/bin/\|docs/superpowers/\(plans\|specs\|backlog\)\|BREAKING-CHANGES\|MIGRATION\|CHANGELOG\|pending-adjustments\|\.superpowers/"`
Expected: no output. Run `python $W/crlf.py` on every edited file; `bash $W/green.sh` green.

- [ ] **Step 6: Commit**

```bash
git add System.Events/README.md System.Generators/README.md BREAKING-CHANGES.md MIGRATION.md CHANGELOG.md docs/superpowers/pending-adjustments.md docs/superpowers/backlog/2026-09-29-system-events-e2.md
git commit -m "Document the System.Events review E1

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 6: Verify the dependents

- [ ] **Step 1:** Run: `LIBS="System.Data/System.Data.csproj System.Net/System.Net.csproj System.Handlers/System.Handlers.csproj AspNetCore.Net/AspNetCore.Net.csproj AspNetCore.AsyncPaged/AspNetCore.AsyncPaged.csproj AotProbe/AotProbe.csproj" TESTS="System.Data.Tests/System.Data.Tests.csproj System.Handlers.Tests/System.Handlers.Tests.csproj" bash $W/green.sh > $W/dependents.log 2>&1; cat $W/dependents.log`
Expected: Data, Net, Handlers 0 warnings; Data 1023/1023, Handlers 184/184. AspNetCore.Net, AspNetCore.AsyncPaged and AotProbe now compile past System.Events: they build, or fail only with errors of their own recorded rows; every other error (a member removed by this plan, a new Data/Net breakage surfacing) becomes a pending-adjustments row, committed as "Record the System.Events E1 breakages of <project>".
- [ ] **Step 2:** Ledger the result.
