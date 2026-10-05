using System.Events.Domain;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Text.Json.Serialization;

namespace System.Events.Benchmarks;

public sealed record Deposited : DomainEvent
{
	public decimal Amount { get; init; }
}

public sealed record OrderShipped : IntegrationEvent
{
	public string Reference { get; init; } = "ORDER-1";
}

/// <summary>An aggregate with one event, raised by <see cref="Deposit"/>.</summary>
public sealed class Account : Aggregate, IAggregateFactory<Account>
{
	public Account() => On<Deposited>(deposited => Balance += deposited.Amount);

	public decimal Balance { get; private set; }

	public static Account Create(CreateArgs args) => new();

	public void Deposit(Guid id, decimal amount) => AppendEvent(new Deposited { StreamId = id, Amount = amount });
}

public sealed class NoopConsumer : IEventConsumer<OrderShipped>
{
	public Task ConsumeAsync(OrderShipped @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public sealed class NoopDepositConsumer : IEventConsumer<Deposited>
{
	public Task ConsumeAsync(Deposited @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

[JsonSerializable(typeof(Deposited))]
[JsonSerializable(typeof(OrderShipped))]
internal sealed partial class BenchEventsJsonContext : JsonSerializerContext;
