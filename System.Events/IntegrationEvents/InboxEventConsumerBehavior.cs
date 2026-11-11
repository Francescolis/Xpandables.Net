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
using System.Data;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace System.Events.IntegrationEvents;

/// <summary>
/// Decorates the consumers of integration events with inbox idempotency checks.
/// </summary>
/// <typeparam name="TEvent">The event type the consumer consumes: an integration event, or a type every event it receives
/// implements, such as <see cref="IIntegrationEvent"/>; an event that is not an <see cref="IIntegrationEvent"/> throws
/// <see cref="InvalidOperationException"/>.</typeparam>
/// <typeparam name="TEventConsumer">The consumer type. Its inbox name is <see cref="IInboxConsumer.Consumer"/> when it
/// implements <see cref="IInboxConsumer"/> (a blank one falls back), else <c>"{TEventConsumer} -&gt; {TEvent}"</c>, both
/// written by <see cref="Type.ToString"/> (no assembly qualification); a default name longer than 500 characters keeps its
/// first 435, a <c>#</c> and the lowercase hex SHA-256 of the whole name.</typeparam>
/// <remarks>An event already processed by the consumer returns without running it. An event another receiver is
/// processing, one that failed and waits for its retry, and one suspended after <see cref="InboxOptions.MaxAttempts"/>
/// throw <see cref="InboxEventDeferredException"/>: the message must not be acknowledged.
/// <para>With the events unit of work (<see cref="EventStoreServiceKeys.UnitOfWork"/>), the receipt, the consumer and the
/// completion run in one transaction, committed once: the consumer's writes through that unit of work and the inbox row
/// are kept or lost together. A failing consumer is rolled back to a savepoint and its failure recorded in the same
/// transaction; a consumer cancelled through its token (a host stopping) is rolled back the same way and its receipt
/// released instead: the attempt is not counted and the event is received again at once; a failing completion or commit throws, and the event is delivered again.</para></remarks>
public sealed partial class InboxEventConsumerBehavior<TEvent, TEventConsumer>(
	TEventConsumer inner,
	IInboxStore inbox,
	ILogger<InboxEventConsumerBehavior<TEvent, TEventConsumer>> logger,
	[FromKeyedServices(EventStoreServiceKeys.UnitOfWork)] IDataUnitOfWork? unitOfWork = null) : IEventConsumer<TEvent>
	where TEvent : class, IEvent
	where TEventConsumer : class, IEventConsumer<TEvent>
{
	// The inbox's Consumer column (DataEventInbox.Consumer, VARCHAR(500) in the scripts).
	private const int MaxConsumerLength = 500;

	// The consumer and its contract without assembly qualification (Type.ToString() writes no Version=): the same across
	// deployments, and one name per contract, so a consumer of an event and of its base type runs for both.
	private static readonly string DefaultConsumer = Fit($"{typeof(TEventConsumer)} -> {typeof(TEvent)}");

	private readonly TEventConsumer _inner = inner ?? throw new ArgumentNullException(nameof(inner));
	private readonly IInboxStore _inbox = inbox ?? throw new ArgumentNullException(nameof(inbox));
	private readonly ILogger<InboxEventConsumerBehavior<TEvent, TEventConsumer>> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

	/// <inheritdoc />
	/// <remarks>Traced as the consumer span <c>consume {EventName} {Consumer}</c> (source <c>Xpandables.Events</c>) when
	/// something listens: the child of the delivered envelope's trace context. A deferral is not an error.</remarks>
	public async Task ConsumeAsync(TEvent @event, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(@event);

		string consumer = _inner is IInboxConsumer { Consumer: { } name } && !string.IsNullOrWhiteSpace(name)
			? name
			: DefaultConsumer;

		// The name and the trace context are those of the envelope the receiver delivers; a consumer run outside a delivery
		// is named after its event type and parented by the current activity.
		Activity? activity = null;
		if (EventsTelemetry.Source.HasListeners())
		{
			IntegrationEventEnvelope? delivery = EventScopes.CurrentDelivery(@event.EventId);
			activity = EventsTelemetry.StartConsume(
				delivery?.EventName ?? typeof(TEvent).Name, @event.EventId, consumer, delivery?.TraceParent, delivery?.TraceState);
		}

		try
		{
			await ConsumeCoreAsync(@event, consumer, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception) when (exception is not InboxEventDeferredException)
		{
			EventsTelemetry.Stop(activity, exception);
			activity = null;
			throw;
		}
		finally
		{
			EventsTelemetry.Stop(activity, failure: null);
		}
	}

	private async Task ConsumeCoreAsync(TEvent @event, string consumer, CancellationToken cancellationToken)
	{
		if (unitOfWork is null)
		{
			await ConsumeOneByOneAsync(@event, consumer, cancellationToken).ConfigureAwait(false);
			return;
		}

		IDataTransaction transaction = await unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
		await using (transaction.ConfigureAwait(false))
		{
			InboxReceiveResult receiveResult = await ReceiveAsync(@event, consumer, cancellationToken).ConfigureAwait(false);

			if (receiveResult.Status is not EventStatus.ACCEPTED)
			{
				// What the receipt wrote (a suspension) is kept.
				await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
				ThrowIfDeferred(@event, consumer, receiveResult);
				return;
			}

			// A savepoint needs a local transaction (not an ambient System.Transactions one): without it, a failing
			// consumer rolls everything back, its receipt included, and the event is delivered again.
			if (unitOfWork.CurrentTransaction is not { IsCompleted: false })
			{
				await _inner.ConsumeAsync(@event, cancellationToken).ConfigureAwait(false);
			}
			else
			{
				IDataTransaction savepoint = await unitOfWork.ConnectionScope
					.BeginSavepointAsync(cancellationToken: cancellationToken)
					.ConfigureAwait(false);
				await using (savepoint.ConfigureAwait(false))
				{
					try
					{
						await _inner.ConsumeAsync(@event, cancellationToken).ConfigureAwait(false);
					}
					catch (Exception exception)
					{
						await RecordFailureAsync(@event, consumer, receiveResult, exception, savepoint, transaction, cancellationToken).ConfigureAwait(false);
						throw;
					}

					await savepoint.CommitAsync(CancellationToken.None).ConfigureAwait(false);
				}
			}

			// The consumer's side effects commit with the completion: neither a cancellation now nor a failure may keep one
			// without the other.
			await _inbox.CompleteAsync(
				CancellationToken.None,
				new CompletedInboxEvent(@event.EventId, consumer) { ClaimId = receiveResult.ClaimId }).ConfigureAwait(false);
			await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
			EventsTelemetry.Count(EventsTelemetry.InboxCompleted, EventsTelemetry.ConsumerTag, consumer);
		}
	}

	// The consumer's writes are rolled back to the savepoint, its failure recorded (or its receipt released, when its caller
	// cancelled it) and committed; a failing recording is logged, the consumer's exception is the one rethrown.
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Logged: the consumer's failure is the one rethrown.")]
	private async Task RecordFailureAsync(
		TEvent @event,
		string consumer,
		InboxReceiveResult receiveResult,
		Exception exception,
		IDataTransaction savepoint,
		IDataTransaction transaction,
		CancellationToken cancellationToken)
	{
		try
		{
			await savepoint.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
			await SettleAsync(@event, consumer, receiveResult, exception, cancellationToken).ConfigureAwait(false);
			await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
		}
		catch (Exception failException)
		{
			using (FailureScope(@event))
			{
				LogInboxFailError(_logger, failException, @event.EventId, consumer);
			}
		}
	}

	// The consumer threw. Cancelled through its caller's token (a host stopping), its receipt is released: the attempt is
	// taken back and the event is received again at once, as the outbox releases an event cancelled in flight. Any other
	// exception is a failed attempt. CancellationToken.None: the caller's token may be the cancelled one.
	private Task SettleAsync(TEvent @event, string consumer, InboxReceiveResult receiveResult, Exception exception, CancellationToken cancellationToken) =>
		exception is OperationCanceledException && cancellationToken.IsCancellationRequested
			? _inbox.ReleaseAsync(
				CancellationToken.None,
				new ReleasedInboxEvent(@event.EventId, consumer, receiveResult.ClaimId ?? Guid.Empty))
			: _inbox.FailAsync(
				CancellationToken.None,
				new FailedInboxEvent(@event.EventId, consumer, EventErrors.Describe(exception)) { ClaimId = receiveResult.ClaimId });

	// Without the events unit of work: the receipt, the consumer's writes and the completion commit one by one.
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A consumer failure is recorded before it is rethrown; a failing recording or completion is logged, the claim expires.")]
	private async Task ConsumeOneByOneAsync(TEvent @event, string consumer, CancellationToken cancellationToken)
	{
		InboxReceiveResult receiveResult = await ReceiveAsync(@event, consumer, cancellationToken).ConfigureAwait(false);

		if (receiveResult.Status is not EventStatus.ACCEPTED)
		{
			ThrowIfDeferred(@event, consumer, receiveResult);
			return;
		}

		try
		{
			await _inner.ConsumeAsync(@event, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			try
			{
				await SettleAsync(@event, consumer, receiveResult, exception, cancellationToken).ConfigureAwait(false);
			}
			catch (Exception failException)
			{
				using (FailureScope(@event))
				{
					LogInboxFailError(_logger, failException, @event.EventId, consumer);
				}
			}

			throw;
		}

		// The consumer's side effects are done: neither a cancellation now nor a failing completion may mark the event
		// failed and run it again. As the scheduler does, a completion that fails is logged and the claim left to expire.
		try
		{
			await _inbox.CompleteAsync(
				CancellationToken.None,
				new CompletedInboxEvent(@event.EventId, consumer) { ClaimId = receiveResult.ClaimId }).ConfigureAwait(false);
			EventsTelemetry.Count(EventsTelemetry.InboxCompleted, EventsTelemetry.ConsumerTag, consumer);
		}
		catch (Exception exception)
		{
			using (FailureScope(@event))
			{
				LogInboxCompleteError(_logger, exception, @event.EventId, consumer);
			}
		}
	}

	// The log scope of a failure: the event's correlation id, id and name (the delivered envelope's, else the event type's).
	private IDisposable? FailureScope(TEvent @event) => EventScopes.Failure(
		_logger, @event.CorrelationId, @event.EventId, EventScopes.CurrentDelivery(@event.EventId)?.EventName ?? typeof(TEvent).Name);

	// A name longer than the column keeps a readable prefix and the SHA-256 of the whole name: stable, and distinct.
	private static string Fit(string name)
	{
		if (name.Length <= MaxConsumerLength)
		{
			return name;
		}

		string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)));
		return string.Concat(name.AsSpan(0, MaxConsumerLength - hash.Length - 1), "#", hash);
	}

	private Task<InboxReceiveResult> ReceiveAsync(TEvent @event, string consumer, CancellationToken cancellationToken) =>
		_inbox.ReceiveAsync(
			@event as IIntegrationEvent ?? throw new InvalidOperationException(
				$"The inbox receives integration events only: '{@event.GetType()}' (consumer '{consumer}') is not an {nameof(IIntegrationEvent)}."),
			consumer,
			visibilityTimeout: null,
			cancellationToken);

	// A duplicate returns; any other status is not processed now: returning would acknowledge the message and lose it.
	// The exception lets the broker (or the caller) deliver it again later.
	private void ThrowIfDeferred(TEvent @event, string consumer, InboxReceiveResult receiveResult)
	{
		if (receiveResult.Status is EventStatus.DUPLICATE)
		{
			EventsTelemetry.Count(EventsTelemetry.InboxDuplicates, EventsTelemetry.ConsumerTag, consumer);
			LogInboxSkipped(_logger, @event.EventId, consumer, receiveResult.Status);
			return;
		}

		LogInboxDeferred(_logger, @event.EventId, consumer, receiveResult.Status);
		throw new InboxEventDeferredException(@event.EventId, consumer, receiveResult.Status, receiveResult.RetryAfter);
	}

	[LoggerMessage(Level = LogLevel.Debug, Message = "Inbox skipped handling for event {EventId} (consumer {Consumer}) with status {Status}")]
	private static partial void LogInboxSkipped(ILogger logger, Guid eventId, string consumer, EventStatus status);

	[LoggerMessage(Level = LogLevel.Debug, Message = "Inbox deferred event {EventId} (consumer {Consumer}) with status {Status}")]
	private static partial void LogInboxDeferred(ILogger logger, Guid eventId, string consumer, EventStatus status);

	[LoggerMessage(Level = LogLevel.Error, Message = "Failed to mark inbox event {EventId} as failed for consumer {Consumer}")]
	private static partial void LogInboxFailError(ILogger logger, Exception exception, Guid eventId, string consumer);

	[LoggerMessage(Level = LogLevel.Error, Message = "Failed to mark inbox event {EventId} as processed for consumer {Consumer}; its claim expires")]
	private static partial void LogInboxCompleteError(ILogger logger, Exception exception, Guid eventId, string consumer);
}
