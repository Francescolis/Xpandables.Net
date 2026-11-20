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

namespace System.Sagas.Tests;

/// <summary>Parallel groups, explicit state machines, observation, deadlines, heartbeats, unexpected events and
/// definition validation, through the harness.</summary>
public sealed class SagaModelTests
{
	private static readonly Guid Id = Guid.CreateVersion7();

	// ---- Parallel groups ----------------------------------------------------------------------------------------------

	private static SagaTestHarness<FulfilmentSaga, FlowData> StartFlow(string key)
	{
		var harness = new SagaTestHarness<FulfilmentSaga, FlowData>(ModelJsonContext.Default);
		harness.Publish(new FlowStarted { Key = key });
		harness.Reply(harness.LastSent<TakePrepaymentRequested>(), new PrepaymentTaken { Key = key });
		return harness;
	}

	[Fact]
	public void AParallelGroup_SendsEveryBranch_AndJoinsWhenAllCompleted()
	{
		SagaTestHarness<FulfilmentSaga, FlowData> harness = StartFlow("f1");
		Assert.Equal("Fulfilment", harness.Instance.CurrentState);
		Assert.Equal(2, harness.Instance.ActiveSteps.Count);

		harness.Reply(harness.LastSent<BookCarrierRequested>(), new CarrierBooked { Key = "f1" });
		Assert.Equal("Fulfilment", harness.Instance.CurrentState);   // still waiting for the stock

		harness.Reply(harness.LastSent<ReserveStockRequested>(), new StockReserved { Key = "f1" });
		Assert.Equal(SagaStatus.Completed, harness.Instance.Status);
	}

	[Fact]
	public void ABranchFailure_WaitsForTheOtherBranch_ThenCompensatesWhatCompleted()
	{
		SagaTestHarness<FulfilmentSaga, FlowData> harness = StartFlow("f2");
		BookCarrierRequested carrier = harness.LastSent<BookCarrierRequested>();

		harness.Reply(harness.LastSent<ReserveStockRequested>(), new StockUnavailable { Key = "f2" });

		Assert.Equal(SagaStatus.Compensating, harness.Instance.Status);
		Assert.Equal("BookCarrier", Assert.Single(harness.Instance.ActiveSteps).Step);   // in flight: awaited
		Assert.DoesNotContain(harness.Sent, message => message is CancelCarrierRequested);

		harness.Reply(carrier, new CarrierBooked { Key = "f2" });

		Assert.Equal(SagaStatus.Compensated, harness.Instance.Status);
		Assert.Single(harness.Sent.OfType<CancelCarrierRequested>());   // completed after the failure: undone
		Assert.Single(harness.Sent.OfType<CancelPrepaymentRequested>());   // the step before the group
		Assert.DoesNotContain(harness.Sent, message => message is ReleaseStockRequested);   // the failed branch did nothing
	}

	// ---- Explicit state machine -----------------------------------------------------------------------------------------

	[Fact]
	public void AStateMachine_FollowsItsGuardedTransitions_AndItsScheduledMessages()
	{
		var harness = new SagaTestHarness<AuctionSaga, AuctionData>(ModelJsonContext.Default);
		harness.Publish(new AuctionOpened { AuctionId = "a1", EndsAfter = TimeSpan.FromHours(1) });
		Assert.Equal("Open", harness.Instance.CurrentState);

		harness.Publish(new BidPlaced { AuctionId = "a1", Amount = 10m });
		harness.Publish(new BidPlaced { AuctionId = "a1", Amount = 5m });   // below the best bid: the guard refuses it
		Assert.Equal(10m, harness.Data.BestBid);
		Assert.Equal("ignored", harness.LastOutcome);

		harness.AdvanceTime(TimeSpan.FromHours(1));   // the scheduled closing time is delivered to the saga
		Assert.Equal("Settling", harness.Instance.CurrentState);
		Assert.Single(harness.Sent.OfType<ChargeWinnerRequested>());

		harness.Reply(harness.LastSent<ChargeWinnerRequested>(), new WinnerCharged { AuctionId = "a1" });
		Assert.Equal(SagaStatus.Completed, harness.Instance.Status);
	}

	[Fact]
	public void TheDeadline_CompensatesARunningSaga()
	{
		var harness = new SagaTestHarness<AuctionSaga, AuctionData>(ModelJsonContext.Default);
		harness.Publish(new AuctionOpened { AuctionId = "a2", EndsAfter = TimeSpan.FromDays(30) });

		harness.AdvanceTime(TimeSpan.FromDays(7));   // the saga's deadline comes first

		Assert.Equal(SagaStatus.Compensated, harness.Instance.Status);
		Assert.Equal(SagaEndReason.DeadlineExceeded, harness.Instance.End?.Reason);
	}

	[Fact]
	public void ObservedEvents_AreRoutedByBusinessKey()
	{
		var harness = new SagaTestHarness<AuctionSaga, AuctionData>(ModelJsonContext.Default);
		harness.Publish(new AuctionOpened { AuctionId = "a3", EndsAfter = TimeSpan.FromHours(1) });

		harness.Publish(new AuctionViewed { AuctionId = "a3" }).Publish(new AuctionViewed { AuctionId = "a3" });

		Assert.Equal(2, harness.Data.Views);
		Assert.Equal("Open", harness.Instance.CurrentState);
	}

	// ---- Heartbeat, unexpected events --------------------------------------------------------------------------------

	[Fact]
	public void AProgressEvent_ExtendsTheStepsTimeout()
	{
		SagaTestHarness<FulfilmentSaga, FlowData> harness = StartFlow("f3");
		harness.AdvanceTime(TimeSpan.FromMinutes(50));
		harness.Reply(harness.LastSent<ReserveStockRequested>(), new StockProgress { Key = "f3" });

		harness.AdvanceTime(TimeSpan.FromMinutes(50));   // past the first timeout, before the renewed one

		Assert.Equal(SagaStatus.Running, harness.Instance.Status);
		Assert.Contains(harness.Instance.ActiveSteps, active => active.Step == "ReserveStock");
	}

	[Fact]
	public void UnderDefer_AnUnexpectedEvent_IsThrownBackToTheInbox()
	{
		SagaTestHarness<FulfilmentSaga, FlowData> harness = StartFlow("f4");

		Assert.Throws<SagaEventDeferredException>(() => harness.Publish(new FlowAudited { Key = "f4" }));
	}

	// ---- Validation ---------------------------------------------------------------------------------------------------

	[Fact]
	public void ASagaWithoutName_IsRejected() =>
		Assert.Throws<SagaDefinitionException>(() => new SagaTestHarness<UnnamedSaga, FlowData>(ModelJsonContext.Default));

	[Fact]
	public void APivotInAParallelGroup_IsRejected() =>
		Assert.Contains("pivot", Assert.Throws<SagaDefinitionException>(() => new SagaTestHarness<PivotInGroupSaga, FlowData>(ModelJsonContext.Default)).Message, StringComparison.Ordinal);

	[Fact]
	public void ATransitionToAnUnknownState_IsRejected() =>
		Assert.Contains("unknown state", Assert.Throws<SagaDefinitionException>(() => new SagaTestHarness<UnknownTargetSaga, FlowData>(ModelJsonContext.Default)).Message, StringComparison.Ordinal);

	[Fact]
	public void AStepWithoutSuccessReply_IsRejected() =>
		Assert.Contains("no success reply", Assert.Throws<SagaDefinitionException>(() => new SagaTestHarness<SilentStepSaga, FlowData>(ModelJsonContext.Default)).Message, StringComparison.Ordinal);
}

// ---- Messages and sagas of these tests -------------------------------------------------------------------------------

public abstract record FlowEvent : IntegrationEvent
{
	public required string Key { get; init; }
}

[EventName("Model.FlowStarted")] public sealed record FlowStarted : FlowEvent;
[EventName("Model.PrepaymentTaken")] public sealed record PrepaymentTaken : FlowEvent;
[EventName("Model.TakePrepaymentRequested")] public sealed record TakePrepaymentRequested : FlowEvent;
[EventName("Model.CancelPrepaymentRequested")] public sealed record CancelPrepaymentRequested : FlowEvent;
[EventName("Model.ReserveStockRequested")] public sealed record ReserveStockRequested : FlowEvent;
[EventName("Model.StockReserved")] public sealed record StockReserved : FlowEvent;
[EventName("Model.StockUnavailable")] public sealed record StockUnavailable : FlowEvent;
[EventName("Model.StockProgress")] public sealed record StockProgress : FlowEvent;
[EventName("Model.ReleaseStockRequested")] public sealed record ReleaseStockRequested : FlowEvent;
[EventName("Model.BookCarrierRequested")] public sealed record BookCarrierRequested : FlowEvent;
[EventName("Model.CarrierBooked")] public sealed record CarrierBooked : FlowEvent;
[EventName("Model.CancelCarrierRequested")] public sealed record CancelCarrierRequested : FlowEvent;
[EventName("Model.FlowAudited")] public sealed record FlowAudited : FlowEvent;

public sealed class FlowData
{
	public string Key { get; set; } = string.Empty;
}

/// <summary>A prepayment, then stock and carrier in parallel.</summary>
[SagaName("Model.Fulfilment")]
public sealed class FulfilmentSaga : Saga<FlowData>
{
	protected override void Configure(ISagaBuilder<FlowData> saga)
	{
		saga.StartWith<FlowStarted>(e => e.Key, (context, e) => context.Data.Key = e.Key)
			.CorrelateBy<FlowAudited>(e => e.Key)
			.WhenUnexpected(UnexpectedEventPolicy.Defer);

		saga.Step("Prepayment")
			.Send(d => new TakePrepaymentRequested { Key = d.Key })
			.On<PrepaymentTaken>()
			.CompensateWith(d => new CancelPrepaymentRequested { Key = d.Key });

		saga.Parallel("Fulfilment", parallel =>
		{
			parallel.Step("ReserveStock")
				.Send(d => new ReserveStockRequested { Key = d.Key })
				.On<StockReserved>()
				.FailOn<StockUnavailable>(_ => new SagaFailure("no stock"))
				.ExtendedBy<StockProgress>()
				.Timeout(TimeSpan.FromHours(1))
				.CompensateWith(d => new ReleaseStockRequested { Key = d.Key });
			parallel.Step("BookCarrier")
				.Send(d => new BookCarrierRequested { Key = d.Key })
				.On<CarrierBooked>()
				.CompensateWith(d => new CancelCarrierRequested { Key = d.Key });
		});
	}
}

[EventName("Model.AuctionOpened")]
public sealed record AuctionOpened : IntegrationEvent
{
	public required string AuctionId { get; init; }
	public required TimeSpan EndsAfter { get; init; }
}

public abstract record AuctionEvent : IntegrationEvent
{
	public required string AuctionId { get; init; }
}

[EventName("Model.BidPlaced")] public sealed record BidPlaced : AuctionEvent { public required decimal Amount { get; init; } }
[EventName("Model.AuctionClosingTime")] public sealed record AuctionClosingTime : AuctionEvent;
[EventName("Model.AuctionViewed")] public sealed record AuctionViewed : AuctionEvent;
[EventName("Model.ChargeWinnerRequested")] public sealed record ChargeWinnerRequested : AuctionEvent;
[EventName("Model.WinnerCharged")] public sealed record WinnerCharged : AuctionEvent;

public sealed class AuctionData
{
	public string AuctionId { get; set; } = string.Empty;
	public decimal BestBid { get; set; }
	public int Views { get; set; }
}

/// <summary>An explicit state machine: bids while open, a scheduled closing time, then a settlement.</summary>
[SagaName("Model.Auction")]
public sealed class AuctionSaga : Saga<AuctionData>
{
	protected override void Configure(ISagaBuilder<AuctionData> saga)
	{
		saga.StartWith<AuctionOpened>(e => e.AuctionId, (context, e) =>
			{
				context.Data.AuctionId = e.AuctionId;
				context.Schedule(new AuctionClosingTime { AuctionId = e.AuctionId }, context.Now + e.EndsAfter);
			})
			.CorrelateBy<BidPlaced>(e => e.AuctionId)
			.CorrelateBy<AuctionClosingTime>(e => e.AuctionId)
			.Observe<AuctionViewed>((context, _) => context.Data.Views++)
			.CorrelateBy<AuctionViewed>(e => e.AuctionId)
			.Deadline(TimeSpan.FromDays(7))
			.InitialState("Open");

		saga.During("Open")
			.On<BidPlaced>().When((d, e) => e.Amount > d.BestBid).Then((context, e) => context.Data.BestBid = e.Amount).Stay()
			.On<AuctionClosingTime>().TransitionTo("Settling");

		saga.Step("Settling")
			.Send(d => new ChargeWinnerRequested { AuctionId = d.AuctionId })
			.On<WinnerCharged>();
	}
}

public sealed class UnnamedSaga : Saga<FlowData>
{
	protected override void Configure(ISagaBuilder<FlowData> saga) =>
		saga.StartWith<FlowStarted>(e => e.Key).Step("A").On<StockReserved>();
}

[SagaName("Model.PivotInGroup")]
public sealed class PivotInGroupSaga : Saga<FlowData>
{
	protected override void Configure(ISagaBuilder<FlowData> saga)
	{
		saga.StartWith<FlowStarted>(e => e.Key);
		saga.Parallel("Group", parallel => parallel.Step("A").On<StockReserved>().Pivot());
	}
}

[SagaName("Model.UnknownTarget")]
public sealed class UnknownTargetSaga : Saga<FlowData>
{
	protected override void Configure(ISagaBuilder<FlowData> saga)
	{
		saga.StartWith<FlowStarted>(e => e.Key);
		saga.During("Open").On<StockReserved>().TransitionTo("Nowhere");
	}
}

[SagaName("Model.SilentStep")]
public sealed class SilentStepSaga : Saga<FlowData>
{
	protected override void Configure(ISagaBuilder<FlowData> saga)
	{
		saga.StartWith<FlowStarted>(e => e.Key);
		saga.Step("A").Send(d => new ReserveStockRequested { Key = d.Key });
	}
}

[JsonSerializable(typeof(FlowData))]
[JsonSerializable(typeof(AuctionData))]
public sealed partial class ModelJsonContext : JsonSerializerContext;
