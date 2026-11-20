using System.Events;
using System.Events.IntegrationEvents;
using System.Sagas;
using System.Text.Json.Serialization;

namespace Marketplace.Api;

/// <summary>How the simulated participants answer an order (a demo, to feed the dashboards with every outcome).</summary>
public enum Scenario
{
	Succeeds,
	PaymentDeclined,
	PaymentFlaky,
	OutOfStock,
	DeliveryRejected,
}

// ---- Messages (integration events). The saga's commands end in "Requested". ------------------------------------------

[EventName("Marketplace.OrderPlaced")]
public sealed record OrderPlaced : IntegrationEvent
{
	public required Guid OrderId { get; init; }
	public required decimal Total { get; init; }
	public Scenario Scenario { get; init; }
}

[EventName("Marketplace.ProcessPaymentRequested")]
public sealed record ProcessPaymentRequested : IntegrationEvent
{
	public required Guid OrderId { get; init; }
	public required decimal Amount { get; init; }
	public required Scenario Scenario { get; init; }
	public required int Attempt { get; init; }
}

[EventName("Marketplace.PaymentSucceeded")]
public sealed record PaymentSucceeded : IntegrationEvent
{
	public required Guid OrderId { get; init; }
	public required Guid PaymentId { get; init; }
}

[EventName("Marketplace.PaymentDeclined")]
public sealed record PaymentDeclined : IntegrationEvent
{
	public required Guid OrderId { get; init; }
	public required string Reason { get; init; }
	public bool Retryable { get; init; }
}

[EventName("Marketplace.RefundPaymentRequested")]
public sealed record RefundPaymentRequested : IntegrationEvent
{
	public required Guid OrderId { get; init; }
	public Guid? PaymentId { get; init; }
}

[EventName("Marketplace.PaymentRefunded")]
public sealed record PaymentRefunded : IntegrationEvent
{
	public required Guid OrderId { get; init; }
}

[EventName("Marketplace.ReserveStockRequested")]
public sealed record ReserveStockRequested : IntegrationEvent
{
	public required Guid OrderId { get; init; }
	public required Scenario Scenario { get; init; }
}

[EventName("Marketplace.StockReserved")]
public sealed record StockReserved : IntegrationEvent
{
	public required Guid OrderId { get; init; }
}

[EventName("Marketplace.OutOfStock")]
public sealed record OutOfStock : IntegrationEvent
{
	public required Guid OrderId { get; init; }
}

[EventName("Marketplace.ReleaseStockRequested")]
public sealed record ReleaseStockRequested : IntegrationEvent
{
	public required Guid OrderId { get; init; }
}

[EventName("Marketplace.CreateDeliveryRequested")]
public sealed record CreateDeliveryRequested : IntegrationEvent
{
	public required Guid OrderId { get; init; }
	public required Scenario Scenario { get; init; }
}

[EventName("Marketplace.DeliveryCreated")]
public sealed record DeliveryCreated : IntegrationEvent
{
	public required Guid OrderId { get; init; }
}

[EventName("Marketplace.DeliveryRejected")]
public sealed record DeliveryRejected : IntegrationEvent
{
	public required Guid OrderId { get; init; }
	public required string Reason { get; init; }
}

[EventName("Marketplace.OrderConfirmed")]
public sealed record OrderConfirmed : IntegrationEvent
{
	public required Guid OrderId { get; init; }
}

[EventName("Marketplace.OrderCancelled")]
public sealed record OrderCancelled : IntegrationEvent
{
	public required Guid OrderId { get; init; }
	public required string Reason { get; init; }
}

// ---- The saga ---------------------------------------------------------------------------------------------------------

public sealed class OrderSagaData
{
	public Guid OrderId { get; set; }
	public decimal Amount { get; set; }
	public Scenario Scenario { get; set; }
	public Guid? PaymentId { get; set; }
	public int PaymentAttempts { get; set; }
}

/// <summary>Payment (retried while the issuer is flaky, refunded on a later failure), stock (released), delivery (the
/// pivot); notifications, analytics and search consume <see cref="OrderConfirmed"/> and <see cref="OrderCancelled"/>.</summary>
[SagaName("Marketplace.Order")]
public sealed class OrderSaga : Saga<OrderSagaData>
{
	protected override void Configure(ISagaBuilder<OrderSagaData> saga)
	{
		saga.StartWith<OrderPlaced>(e => e.OrderId.ToString("N"), (context, e) =>
			{
				context.Data.OrderId = e.OrderId;
				context.Data.Amount = e.Total;
				context.Data.Scenario = e.Scenario;
			})
			.Deadline(TimeSpan.FromHours(72))
			.OnCompleted(d => new OrderConfirmed { OrderId = d.OrderId })
			.OnCompensated((d, end) => new OrderCancelled { OrderId = d.OrderId, Reason = end.Detail ?? end.Reason.ToString() });

		saga.Step("Payment")
			.Send(d => new ProcessPaymentRequested { OrderId = d.OrderId, Amount = d.Amount, Scenario = d.Scenario, Attempt = ++d.PaymentAttempts })
			.On<PaymentSucceeded>((d, e) => d.PaymentId = e.PaymentId)
			.FailOn<PaymentDeclined>(e => new SagaFailure(e.Reason, e.Retryable))
			.Timeout(TimeSpan.FromMinutes(15))
			.Retry(new SagaRetryPolicy(3, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10)))
			.CompensateWith(d => new RefundPaymentRequested { OrderId = d.OrderId, PaymentId = d.PaymentId })
			.CompensationConfirmedBy<PaymentRefunded>();

		saga.Step("Stock")
			.Send(d => new ReserveStockRequested { OrderId = d.OrderId, Scenario = d.Scenario })
			.On<StockReserved>()
			.FailOn<OutOfStock>(_ => new SagaFailure("out of stock"))
			.Timeout(TimeSpan.FromMinutes(10))
			.CompensateWith(d => new ReleaseStockRequested { OrderId = d.OrderId });

		saga.Step("Delivery")
			.Send(d => new CreateDeliveryRequested { OrderId = d.OrderId, Scenario = d.Scenario })
			.On<DeliveryCreated>()
			.FailOn<DeliveryRejected>(e => new SagaFailure(e.Reason))
			.Timeout(TimeSpan.FromHours(48))
			.Pivot();
	}
}

// ---- The participants (other services in a real system), with a random latency ------------------------------------------

public sealed class PaymentService(IOutboxStore outbox) : IEventConsumer<ProcessPaymentRequested>, IEventConsumer<RefundPaymentRequested>
{
	public async Task ConsumeAsync(ProcessPaymentRequested @event, CancellationToken cancellationToken = default)
	{
		await Latency.WaitAsync(cancellationToken);
		IIntegrationEvent reply = @event.Scenario switch
		{
			Scenario.PaymentDeclined => new PaymentDeclined { OrderId = @event.OrderId, Reason = "insufficient funds" },
			Scenario.PaymentFlaky when @event.Attempt < 2 => new PaymentDeclined { OrderId = @event.OrderId, Reason = "issuer unavailable", Retryable = true },
			_ => new PaymentSucceeded { OrderId = @event.OrderId, PaymentId = Guid.CreateVersion7() },
		};
		await outbox.EnqueueAsync([reply], cancellationToken);
	}

	public async Task ConsumeAsync(RefundPaymentRequested @event, CancellationToken cancellationToken = default)
	{
		await Latency.WaitAsync(cancellationToken);
		await outbox.EnqueueAsync([new PaymentRefunded { OrderId = @event.OrderId }], cancellationToken);
	}
}

public sealed class StockService(IOutboxStore outbox) : IEventConsumer<ReserveStockRequested>, IEventConsumer<ReleaseStockRequested>
{
	public async Task ConsumeAsync(ReserveStockRequested @event, CancellationToken cancellationToken = default)
	{
		await Latency.WaitAsync(cancellationToken);
		await outbox.EnqueueAsync(
			[@event.Scenario == Scenario.OutOfStock ? new OutOfStock { OrderId = @event.OrderId } : new StockReserved { OrderId = @event.OrderId }],
			cancellationToken);
	}

	public Task ConsumeAsync(ReleaseStockRequested @event, CancellationToken cancellationToken = default) => Latency.WaitAsync(cancellationToken);
}

public sealed class DeliveryService(IOutboxStore outbox) : IEventConsumer<CreateDeliveryRequested>
{
	public async Task ConsumeAsync(CreateDeliveryRequested @event, CancellationToken cancellationToken = default)
	{
		await Latency.WaitAsync(cancellationToken);
		await outbox.EnqueueAsync(
			[@event.Scenario == Scenario.DeliveryRejected
				? new DeliveryRejected { OrderId = @event.OrderId, Reason = "no carrier available" }
				: new DeliveryCreated { OrderId = @event.OrderId }],
			cancellationToken);
	}
}

internal static class Latency
{
	public static Task WaitAsync(CancellationToken cancellationToken) =>
		Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(5, 120)), cancellationToken);
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(OrderSagaData))]
[JsonSerializable(typeof(OrderPlaced))]
[JsonSerializable(typeof(ProcessPaymentRequested))]
[JsonSerializable(typeof(PaymentSucceeded))]
[JsonSerializable(typeof(PaymentDeclined))]
[JsonSerializable(typeof(RefundPaymentRequested))]
[JsonSerializable(typeof(PaymentRefunded))]
[JsonSerializable(typeof(ReserveStockRequested))]
[JsonSerializable(typeof(StockReserved))]
[JsonSerializable(typeof(OutOfStock))]
[JsonSerializable(typeof(ReleaseStockRequested))]
[JsonSerializable(typeof(CreateDeliveryRequested))]
[JsonSerializable(typeof(DeliveryCreated))]
[JsonSerializable(typeof(DeliveryRejected))]
[JsonSerializable(typeof(OrderConfirmed))]
[JsonSerializable(typeof(OrderCancelled))]
[JsonSerializable(typeof(PlaceOrder))]
[JsonSerializable(typeof(OrderAccepted))]
[JsonSerializable(typeof(LoadStarted))]
public sealed partial class MarketplaceJsonContext : JsonSerializerContext;

public sealed record PlaceOrder(decimal Total, Scenario Scenario = Scenario.Succeeds);

public sealed record OrderAccepted(Guid OrderId);

public sealed record LoadStarted(int Orders);
