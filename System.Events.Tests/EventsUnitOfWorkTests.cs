using System.Data;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;
using System.Reflection;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>One events unit of work shared by the stores, one registration path, no obsolete member.</summary>
public sealed class EventsUnitOfWorkTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact]
	public async Task EventsUnitOfWork_WithoutAFactory_IsTheScopesDefaultUnitOfWork()
	{
		await using ServiceProvider provider = _database.CreateProvider(configure: services =>
			services.AddKeyedScoped<IDataUnitOfWork>("other", (_, _) => throw new InvalidOperationException("not used")));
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
			services.AddXEventUnitOfWork(sp =>
			{
				created++;
				return (IDataUnitOfWork)unitOfWork.ImplementationFactory!(sp);
			});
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
			.SelectMany(type => type.GetMembers(members).Prepend(type))
			// The compiler marks the constructors of types with required members [Obsolete] (with [CompilerFeatureRequired]).
			.Where(member => member.IsDefined(typeof(ObsoleteAttribute), inherit: false)
				&& !member.IsDefined(typeof(CompilerFeatureRequiredAttribute), inherit: false))
			.Select(member => $"{member.DeclaringType?.Name}.{member.Name}")];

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
		private int _count;

		public int Count => Volatile.Read(ref _count);

		public void Increment() => Interlocked.Increment(ref _count);
	}

	public sealed class CountingShippedConsumer(CallCounter calls) : IEventConsumer<SqliteShipped>
	{
		public Task ConsumeAsync(SqliteShipped @event, CancellationToken cancellationToken = default)
		{
			calls.Increment();
			return Task.CompletedTask;
		}
	}
}
