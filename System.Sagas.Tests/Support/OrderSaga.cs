/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Events;
using System.Events.IntegrationEvents;
using System.Text.Json.Serialization;

namespace System.Sagas.Tests.Support;

// ---- Messages of the marketplace order (participants: payments, inventory, delivery) ----------------------------------

[EventName("Test.OrderPlaced")]
public sealed record OrderPlaced : IntegrationEvent
{
	public required Guid OrderId { get; init; }
	public required decimal Total { get; init; }
}

[EventName("Test.ProcessPaymentRequested")]
public sealed record ProcessPaymentRequested : IntegrationEvent
{
	public required Guid OrderId { get; init; }
	public required decimal Amount { get; init; }
}

[EventName("Test.PaymentSucceeded")]
public sealed record PaymentSucceeded : IntegrationEvent
{
	public required Guid OrderId { get; init; }
	public required Guid PaymentId { get; init; }
}

[EventName("Test.PaymentDeclined")]
public sealed record PaymentDeclined : IntegrationEvent
{
	public required Guid OrderId { get; init; }
	public required string Reason { get; init; }
	public bool Retryable { get; init; }
}

[EventName("Test.RefundPaymentRequested")]
public sealed record RefundPaymentRequested : IntegrationEvent
{
	public required Guid OrderId { get; init; }
	public Guid? PaymentId { get; init; }
}

[EventName("Test.PaymentRefunded")]
public sealed record PaymentRefunded : IntegrationEvent
{
	public required Guid OrderId { get; init; }
}

[EventName("Test.ReserveInventoryRequested")]
public sealed record ReserveInventoryRequested : IntegrationEvent
{
	public required Guid OrderId { get; init; }
}

[EventName("Test.InventoryReserved")]
public sealed record InventoryReserved : IntegrationEvent
{
	public required Guid OrderId { get; init; }
	public required Guid ReservationId { get; init; }
}

[EventName("Test.InventoryUnavailable")]
public sealed record InventoryUnavailable : IntegrationEvent
{
	public required Guid OrderId { get; init; }
}

[EventName("Test.ReleaseInventoryRequested")]
public sealed record ReleaseInventoryRequested : IntegrationEvent
{
	public required Guid OrderId { get; init; }
}

[EventName("Test.CreateDeliveryRequested")]
public sealed record CreateDeliveryRequested : IntegrationEvent
{
	public required Guid OrderId { get; init; }
}

[EventName("Test.DeliveryCreated")]
public sealed record DeliveryCreated : IntegrationEvent
{
	public required Guid OrderId { get; init; }
}

[EventName("Test.DeliveryRejected")]
public sealed record DeliveryRejected : IntegrationEvent
{
	public required Guid OrderId { get; init; }
	public required string Reason { get; init; }
}

[EventName("Test.NotifyCustomerRequested")]
public sealed record NotifyCustomerRequested : IntegrationEvent
{
	public required Guid OrderId { get; init; }
}

[EventName("Test.CustomerNotified")]
public sealed record CustomerNotified : IntegrationEvent
{
	public required Guid OrderId { get; init; }
}

[EventName("Test.OrderConfirmed")]
public sealed record OrderConfirmed : IntegrationEvent
{
	public required Guid OrderId { get; init; }
}

[EventName("Test.OrderCancelled")]
public sealed record OrderCancelled : IntegrationEvent
{
	public required Guid OrderId { get; init; }
	public required string Reason { get; init; }
}

[EventName("Test.OrderFailed")]
public sealed record OrderFailed : IntegrationEvent
{
	public required Guid OrderId { get; init; }
}

public sealed class OrderData
{
	public Guid OrderId { get; set; }
	public decimal Amount { get; set; }
	public Guid? PaymentId { get; set; }
	public Guid? ReservationId { get; set; }
	public bool Delivered { get; set; }
}

/// <summary>Payment, inventory, delivery (the pivot), then a notification that must eventually succeed.</summary>
[SagaName("Test.Order", Version = 1)]
public sealed class OrderSaga : Saga<OrderData>
{
	protected override void Configure(ISagaBuilder<OrderData> saga)
	{
		saga.StartWith<OrderPlaced>(
				e => e.OrderId.ToString("N"),
				(context, e) => (context.Data.OrderId, context.Data.Amount) = (e.OrderId, e.Total))
			.Deadline(TimeSpan.FromHours(72))
			.OnCompleted(d => new OrderConfirmed { OrderId = d.OrderId })
			.OnCompensated((d, end) => new OrderCancelled { OrderId = d.OrderId, Reason = end.Reason.ToString() })
			.OnFailed((d, _) => new OrderFailed { OrderId = d.OrderId });

		saga.Step<ProcessPayment>();

		saga.Step("Inventory")
			.Send(d => new ReserveInventoryRequested { OrderId = d.OrderId })
			.On<InventoryReserved>((d, e) => d.ReservationId = e.ReservationId)
			.FailOn<InventoryUnavailable>(_ => new SagaFailure("out of stock"))
			.Timeout(TimeSpan.FromMinutes(10))
			.CompensateWith(d => new ReleaseInventoryRequested { OrderId = d.OrderId });

		saga.Step("Delivery")
			.Send(d => new CreateDeliveryRequested { OrderId = d.OrderId })
			.On<DeliveryCreated>((d, _) => d.Delivered = true)
			.FailOn<DeliveryRejected>(e => new SagaFailure(e.Reason))
			.Timeout(TimeSpan.FromHours(48))
			.Pivot();

		saga.Step("Notification")
			.Send(d => new NotifyCustomerRequested { OrderId = d.OrderId })
			.On<CustomerNotified>()
			.Timeout(TimeSpan.FromMinutes(5))
			.Retry(new SagaRetryPolicy(2, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1)))
			.Retriable();
	}
}

public sealed class ProcessPayment : SagaStep<OrderData>
{
	public override string Name => "Payment";

	protected override void Configure(ISagaStepBuilder<OrderData> step) => step
		.Send(d => new ProcessPaymentRequested { OrderId = d.OrderId, Amount = d.Amount })
		.On<PaymentSucceeded>((d, e) => d.PaymentId = e.PaymentId)
		.FailOn<PaymentDeclined>(e => new SagaFailure(e.Reason, e.Retryable))
		.Timeout(TimeSpan.FromMinutes(15))
		.Retry(new SagaRetryPolicy(3, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(10)))
		.CompensateWith(d => new RefundPaymentRequested { OrderId = d.OrderId, PaymentId = d.PaymentId })
		.CompensationConfirmedBy<PaymentRefunded>();
}

[JsonSerializable(typeof(OrderData))]
[JsonSerializable(typeof(OrderPlaced))]
[JsonSerializable(typeof(ProcessPaymentRequested))]
[JsonSerializable(typeof(PaymentSucceeded))]
[JsonSerializable(typeof(PaymentDeclined))]
[JsonSerializable(typeof(RefundPaymentRequested))]
[JsonSerializable(typeof(PaymentRefunded))]
[JsonSerializable(typeof(ReserveInventoryRequested))]
[JsonSerializable(typeof(InventoryReserved))]
[JsonSerializable(typeof(InventoryUnavailable))]
[JsonSerializable(typeof(ReleaseInventoryRequested))]
[JsonSerializable(typeof(CreateDeliveryRequested))]
[JsonSerializable(typeof(DeliveryCreated))]
[JsonSerializable(typeof(DeliveryRejected))]
[JsonSerializable(typeof(NotifyCustomerRequested))]
[JsonSerializable(typeof(CustomerNotified))]
[JsonSerializable(typeof(OrderConfirmed))]
[JsonSerializable(typeof(OrderCancelled))]
[JsonSerializable(typeof(OrderFailed))]
public sealed partial class TestJsonContext : JsonSerializerContext;
