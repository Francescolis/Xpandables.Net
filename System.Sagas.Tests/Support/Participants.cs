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

namespace System.Sagas.Tests.Support;

/// <summary>How the participants answer.</summary>
public sealed class Participants
{
	public bool DeliveryRejects { get; set; }
	public bool PaymentSilent { get; set; }
	public int Payments { get; set; }
	public int Refunds { get; set; }
	public int Releases { get; set; }
}

public sealed class PaymentsParticipant(Participants script, IOutboxStore outbox) : IEventConsumer<ProcessPaymentRequested>
{
	public async Task ConsumeAsync(ProcessPaymentRequested @event, CancellationToken cancellationToken)
	{
		script.Payments++;
		if (!script.PaymentSilent)
		{
			await outbox.EnqueueAsync([new PaymentSucceeded { OrderId = @event.OrderId, PaymentId = Guid.CreateVersion7() }], cancellationToken);
		}
	}
}

public sealed class RefundsParticipant(Participants script, IOutboxStore outbox) : IEventConsumer<RefundPaymentRequested>
{
	public async Task ConsumeAsync(RefundPaymentRequested @event, CancellationToken cancellationToken)
	{
		script.Refunds++;
		await outbox.EnqueueAsync([new PaymentRefunded { OrderId = @event.OrderId }], cancellationToken);
	}
}

public sealed class InventoryParticipant(IOutboxStore outbox) : IEventConsumer<ReserveInventoryRequested>
{
	public Task ConsumeAsync(ReserveInventoryRequested @event, CancellationToken cancellationToken) =>
		outbox.EnqueueAsync([new InventoryReserved { OrderId = @event.OrderId, ReservationId = Guid.CreateVersion7() }], cancellationToken);
}

public sealed class ReleaseParticipant(Participants script) : IEventConsumer<ReleaseInventoryRequested>
{
	public Task ConsumeAsync(ReleaseInventoryRequested @event, CancellationToken cancellationToken)
	{
		script.Releases++;
		return Task.CompletedTask;
	}
}

public sealed class DeliveryParticipant(Participants script, IOutboxStore outbox) : IEventConsumer<CreateDeliveryRequested>
{
	public Task ConsumeAsync(CreateDeliveryRequested @event, CancellationToken cancellationToken) =>
		outbox.EnqueueAsync(
			[script.DeliveryRejects
				? new DeliveryRejected { OrderId = @event.OrderId, Reason = "no carrier" }
				: new DeliveryCreated { OrderId = @event.OrderId }],
			cancellationToken);
}

public sealed class NotificationParticipant(IOutboxStore outbox) : IEventConsumer<NotifyCustomerRequested>
{
	public Task ConsumeAsync(NotifyCustomerRequested @event, CancellationToken cancellationToken) =>
		outbox.EnqueueAsync([new CustomerNotified { OrderId = @event.OrderId }], cancellationToken);
}
