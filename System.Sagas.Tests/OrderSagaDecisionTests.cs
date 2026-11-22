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
using System.Sagas.Tests.Support;

namespace System.Sagas.Tests;

/// <summary>The decisions of a linear orchestrated saga, through the harness (no database).</summary>
public sealed class OrderSagaDecisionTests
{
	private static readonly Guid OrderId = Guid.CreateVersion7();

	private static SagaTestHarness<OrderSaga, OrderData> Started()
	{
		var harness = new SagaTestHarness<OrderSaga, OrderData>(TestJsonContext.Default);
		harness.Publish(new OrderPlaced { OrderId = OrderId, Total = 120m });
		return harness;
	}

	private static SagaTestHarness<OrderSaga, OrderData> AtDelivery()
	{
		SagaTestHarness<OrderSaga, OrderData> harness = Started();
		harness.Reply(harness.LastSent<ProcessPaymentRequested>(), new PaymentSucceeded { OrderId = OrderId, PaymentId = Guid.NewGuid() });
		harness.Reply(harness.LastSent<ReserveInventoryRequested>(), new InventoryReserved { OrderId = OrderId, ReservationId = Guid.NewGuid() });
		return harness;
	}

	[Fact]
	public void HappyPath_RunsTheStepsInOrder_AndCompletes()
	{
		SagaTestHarness<OrderSaga, OrderData> harness = AtDelivery();
		Assert.Equal("Delivery", harness.Instance.CurrentState);

		harness.Reply(harness.LastSent<CreateDeliveryRequested>(), new DeliveryCreated { OrderId = OrderId });
		Assert.Equal("Notification", harness.Instance.CurrentState);
		Assert.True(harness.Instance.PastPivot);
		Assert.Empty(harness.Instance.CompletedSteps);   // nothing is compensated past the pivot

		harness.Reply(harness.LastSent<NotifyCustomerRequested>(), new CustomerNotified { OrderId = OrderId });

		Assert.Equal(SagaStatus.Completed, harness.Instance.Status);
		Assert.Equal(SagaEndReason.Completed, harness.Instance.End?.Reason);
		Assert.True(harness.Data.Delivered);
		Assert.Equal(120m, harness.Data.Amount);
		Assert.NotNull(harness.Data.PaymentId);
		Assert.Equal(OrderId, harness.LastSent<OrderConfirmed>().OrderId);
		Assert.Equal(
			[typeof(ProcessPaymentRequested), typeof(ReserveInventoryRequested), typeof(CreateDeliveryRequested), typeof(NotifyCustomerRequested), typeof(OrderConfirmed)],
			harness.Sent.Select(message => message.GetType()));
		Assert.Contains(harness.History, record => record.Kind == SagaHistoryKind.Created);
		Assert.Equal(SagaHistoryKind.Completed, harness.History[^1].Kind);
	}

	[Fact]
	public void Commands_ArePartitionedByTheSaga()
	{
		SagaTestHarness<OrderSaga, OrderData> harness = Started();

		Assert.Equal(harness.Instance.Id.ToString("N"), harness.LastSent<ProcessPaymentRequested>().PartitionKey);
	}

	[Fact]
	public void AFailureBeforeThePivot_CompensatesInReverseOrder_WaitingForConfirmations()
	{
		SagaTestHarness<OrderSaga, OrderData> harness = AtDelivery();

		harness.Reply(harness.LastSent<CreateDeliveryRequested>(), new DeliveryRejected { OrderId = OrderId, Reason = "no carrier" });

		// Inventory first (no confirmation awaited), then payment, whose refund is awaited.
		Assert.Equal(SagaStatus.Compensating, harness.Instance.Status);
		Assert.Equal([typeof(ReleaseInventoryRequested), typeof(RefundPaymentRequested)], harness.Sent.Skip(3).Select(message => message.GetType()));
		Assert.Equal(SagaStepPhase.Compensating, Assert.Single(harness.Instance.ActiveSteps).Phase);

		harness.Reply(harness.LastSent<RefundPaymentRequested>(), new PaymentRefunded { OrderId = OrderId });

		Assert.Equal(SagaStatus.Compensated, harness.Instance.Status);
		Assert.Equal(SagaEndReason.StepFailed, harness.Instance.End?.Reason);
		Assert.Equal("no carrier", harness.Instance.End?.Detail);
		Assert.Equal(nameof(SagaEndReason.StepFailed), harness.LastSent<OrderCancelled>().Reason);
	}

	[Fact]
	public void ATransientFailure_IsRetriedAfterTheBackoff()
	{
		SagaTestHarness<OrderSaga, OrderData> harness = Started();

		harness.Reply(harness.LastSent<ProcessPaymentRequested>(), new PaymentDeclined { OrderId = OrderId, Reason = "issuer unavailable", Retryable = true });
		Assert.Equal("step retried", harness.LastOutcome);
		Assert.Single(harness.Sent.OfType<ProcessPaymentRequested>());

		harness.AdvanceTime(TimeSpan.FromSeconds(59));
		Assert.Single(harness.Sent.OfType<ProcessPaymentRequested>());

		harness.AdvanceTime(TimeSpan.FromSeconds(1));   // the base delay: one minute
		Assert.Equal(2, harness.Sent.OfType<ProcessPaymentRequested>().Count());
		Assert.Equal(2, Assert.Single(harness.Instance.ActiveSteps).Attempt);

		harness.Reply(harness.LastSent<ProcessPaymentRequested>(), new PaymentSucceeded { OrderId = OrderId, PaymentId = Guid.NewGuid() });
		Assert.Equal("Inventory", harness.Instance.CurrentState);
	}

	[Fact]
	public void ANonTransientFailureOfTheFirstStep_CompensatesNothing()
	{
		SagaTestHarness<OrderSaga, OrderData> harness = Started();

		harness.Reply(harness.LastSent<ProcessPaymentRequested>(), new PaymentDeclined { OrderId = OrderId, Reason = "insufficient funds" });

		Assert.Equal(SagaStatus.Compensated, harness.Instance.Status);
		Assert.DoesNotContain(harness.Sent, message => message is RefundPaymentRequested);
		Assert.Equal("insufficient funds", harness.Instance.End?.Detail);
	}

	[Fact]
	public void ATimeoutWithoutRetryLeft_CompensatesTheStepInFlight()
	{
		SagaTestHarness<OrderSaga, OrderData> harness = Started();

		// Three attempts of 15 minutes, with one then two minutes between them.
		harness.AdvanceTime(TimeSpan.FromMinutes(15)).AdvanceTime(TimeSpan.FromMinutes(1));
		Assert.Equal(2, harness.Sent.OfType<ProcessPaymentRequested>().Count());
		harness.AdvanceTime(TimeSpan.FromMinutes(15)).AdvanceTime(TimeSpan.FromMinutes(2));
		Assert.Equal(3, harness.Sent.OfType<ProcessPaymentRequested>().Count());
		harness.AdvanceTime(TimeSpan.FromMinutes(15));

		// Its outcome is unknown: the payment is refunded anyway (a refund of nothing succeeds).
		Assert.Equal(SagaStatus.Compensating, harness.Instance.Status);
		Assert.Equal(SagaEndReason.TimedOut, harness.Instance.End?.Reason);
		Assert.Single(harness.Sent.OfType<RefundPaymentRequested>());
	}

	[Fact]
	public void AStaleTimeout_IsIgnored()
	{
		SagaTestHarness<OrderSaga, OrderData> harness = AtDelivery();   // payment and inventory replied in time

		harness.AdvanceTime(TimeSpan.FromMinutes(15));   // their timeouts, now stale

		Assert.Equal(SagaStatus.Running, harness.Instance.Status);
		Assert.Contains(harness.History, record => record is { Kind: SagaHistoryKind.MessageIgnored, Detail: "stale timeout" });
	}

	[Fact]
	public void ALateSuccessAfterCompensation_IsCompensatedAgain()
	{
		SagaTestHarness<OrderSaga, OrderData> harness = Started();
		ProcessPaymentRequested first = harness.LastSent<ProcessPaymentRequested>();
		harness.Cancel("customer changed their mind");
		Assert.Single(harness.Sent.OfType<RefundPaymentRequested>());
		harness.Reply(harness.LastSent<RefundPaymentRequested>(), new PaymentRefunded { OrderId = OrderId });
		Assert.Equal(SagaStatus.Compensated, harness.Instance.Status);

		// The payment was processed after all, after its refund.
		harness.Reply(first, new PaymentSucceeded { OrderId = OrderId, PaymentId = Guid.NewGuid() });

		Assert.Equal(2, harness.Sent.OfType<RefundPaymentRequested>().Count());
		Assert.Equal(SagaHistoryKind.LateReplyCompensated, harness.History[^1].Kind);
	}

	[Fact]
	public void AFailureAfterThePivot_FailsTheSaga_AndAnOperatorRetryResumesIt()
	{
		SagaTestHarness<OrderSaga, OrderData> harness = AtDelivery();
		harness.Reply(harness.LastSent<CreateDeliveryRequested>(), new DeliveryCreated { OrderId = OrderId });

		// The notification times out twice (its two attempts): past the pivot, nothing is compensated.
		harness.AdvanceTime(TimeSpan.FromMinutes(5)).AdvanceTime(TimeSpan.FromMinutes(1)).AdvanceTime(TimeSpan.FromMinutes(5));

		Assert.Equal(SagaStatus.Failed, harness.Instance.Status);
		Assert.Equal(SagaEndReason.TimedOut, harness.Instance.End?.Reason);
		Assert.Single(harness.Sent.OfType<OrderFailed>());
		Assert.DoesNotContain(harness.Sent, message => message is RefundPaymentRequested or ReleaseInventoryRequested);

		harness.Retry();
		Assert.Equal(SagaStatus.Running, harness.Instance.Status);
		Assert.Equal(3, harness.Sent.OfType<NotifyCustomerRequested>().Count());

		harness.Reply(harness.LastSent<NotifyCustomerRequested>(), new CustomerNotified { OrderId = OrderId });
		Assert.Equal(SagaStatus.Completed, harness.Instance.Status);
	}

	[Fact]
	public void ACancellationPastThePivot_IsRefused()
	{
		SagaTestHarness<OrderSaga, OrderData> harness = AtDelivery();
		harness.Reply(harness.LastSent<CreateDeliveryRequested>(), new DeliveryCreated { OrderId = OrderId });

		harness.Cancel("too late");

		Assert.Equal(SagaStatus.Running, harness.Instance.Status);
		Assert.Equal(SagaHistoryKind.CancellationRefused, harness.History[^1].Kind);
	}

	[Fact]
	public void TheSameStartEventTwice_StartsOneInstance()
	{
		SagaTestHarness<OrderSaga, OrderData> harness = Started();

		harness.Publish(new OrderPlaced { OrderId = OrderId, Total = 999m });

		Assert.Single(harness.Instances);
		Assert.Equal(120m, harness.Data.Amount);
		Assert.Equal("ignored", harness.LastOutcome);
	}

	[Fact]
	public void AReplyWithoutCorrelation_IsIgnored()
	{
		SagaTestHarness<OrderSaga, OrderData> harness = Started();

		harness.Publish(new PaymentSucceeded { OrderId = OrderId, PaymentId = Guid.NewGuid() });   // no causation, no business key

		Assert.Equal("Payment", harness.Instance.CurrentState);
		Assert.Equal("ignored", harness.LastOutcome);
	}

	[Fact]
	public void TheDefinition_DescribesItsStatesAndDiagram()
	{
		ISagaDefinition definition = new SagaTestHarness<OrderSaga, OrderData>(TestJsonContext.Default).Definition;

		Assert.Equal("Test.Order", definition.Name);
		Assert.Equal(["Payment", "Inventory", "Delivery", "Notification"], definition.Steps);
		Assert.Contains(typeof(PaymentRefunded), definition.HandledEvents);
		string diagram = definition.ToMermaid();
		Assert.StartsWith("stateDiagram-v2", diagram, StringComparison.Ordinal);
		Assert.Contains("[*] --> Payment : OrderPlaced", diagram, StringComparison.Ordinal);
		Assert.Contains("Notification --> Failed", diagram, StringComparison.Ordinal);
		Assert.Contains("Payment --> Compensating", diagram, StringComparison.Ordinal);
	}
}
