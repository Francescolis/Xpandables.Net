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
using System.Diagnostics;
using System.Events.DomainEvents;
using System.Globalization;

using Microsoft.Extensions.Logging;

namespace System.Events.Data;

/// <summary>
/// A named all-streams subscription: at each poll it takes or renews its lease, reads the batch after its checkpoint,
/// delivers it, and saves the checkpoint. Inside a batch, once half the lease has elapsed (on the store's clock) since it
/// was taken or renewed, it saves the checkpoint with a renewed lease; when that save reports the lease lost (another
/// instance owns the row) or the checkpoint moved, the batch stops. A failing delivery follows the poison policy; a
/// failing poll is logged and retried after a backoff (the polling interval doubled per failure, at most 30 seconds).
/// However it ends — disposal or its cancellation token — the subscription releases the lease. The lease is renewed
/// between deliveries only: a delivery that outlasts half the lease lets it expire meanwhile.
/// </summary>
internal sealed partial class AllStreamsSubscription<TDataEventDomain, TDataEventSnapshot> : IAsyncDisposable
	where TDataEventDomain : class, IDataEventDomain
	where TDataEventSnapshot : class, IDataEventSnapshot
{
	private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

	// The subscription whose callback runs on this flow: its own disposal must not wait for that callback.
	private static readonly AsyncLocal<object?> Delivering = new();

	private readonly EventStore<TDataEventDomain, TDataEventSnapshot> _store;
	private readonly string _name;
	private readonly string _owner = string.Create(CultureInfo.InvariantCulture,
		$"{Environment.MachineName}/{Environment.ProcessId}/{Guid.CreateVersion7():N}");
	private readonly SubscriptionStartFrom _startFrom;
	private readonly SubscriptionOptions _options;
	private readonly TimeSpan _pollingInterval;
	private readonly Func<EventEnvelope, CancellationToken, ValueTask> _onEvent;
	private readonly ILogger _logger;
	private readonly CancellationTokenSource _cts;
	private readonly Task _loop;
	private int _disposed;

	public AllStreamsSubscription(
		EventStore<TDataEventDomain, TDataEventSnapshot> store,
		SubscribeToAllStreamsRequest request,
		ILogger logger,
		CancellationToken cancellationToken)
	{
		_store = store;
		_name = request.Name;
		_startFrom = request.StartFrom;
		_options = request.Options ?? new SubscriptionOptions();
		ArgumentNullException.ThrowIfNull(_options.OnError, nameof(request));
		ArgumentOutOfRangeException.ThrowIfLessThan(_options.BatchSize, 1, nameof(request));
		ArgumentOutOfRangeException.ThrowIfLessThan(_options.LeaseDuration, TimeSpan.FromSeconds(1), nameof(request));

		// The lease is written as a whole number of seconds added to database time (DATEADD takes an int).
		ArgumentOutOfRangeException.ThrowIfGreaterThan(_options.LeaseDuration, TimeSpan.FromSeconds(int.MaxValue), nameof(request));
		_pollingInterval = request.PollingInterval > TimeSpan.Zero ? request.PollingInterval : TimeSpan.FromMilliseconds(1);
		_onEvent = request.OnEvent;
		_logger = logger;
		_cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		_loop = RunAsync();
	}

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A subscription outlives any one failure: it logs and retries until disposed.")]
	private async Task RunAsync()
	{
		// Leaves the constructor before the first poll.
		await Task.Yield();

		CancellationToken token = _cts.Token;
		int errors = 0;
		try
		{
			while (!token.IsCancellationRequested)
			{
				TimeSpan wait;
				try
				{
					wait = await _store.InScopeAsync(PollOnceAsync, token).ConfigureAwait(false);
					errors = 0;
				}
				catch (OperationCanceledException) when (token.IsCancellationRequested)
				{
					return;
				}
				catch (Exception exception)
				{
					errors++;
					wait = Backoff(errors);
					LogPollFailed(_logger, exception, _name, errors, wait);
				}

				if (wait > TimeSpan.Zero)
				{
					try
					{
						await Task.Delay(wait, token).ConfigureAwait(false);
					}
					catch (OperationCanceledException)
					{
						return;
					}
				}
			}
		}
		finally
		{
			// Disposed or ended by its token: another instance takes over at once.
			await ReleaseAsync().ConfigureAwait(false);
		}
	}

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "The lease expires anyway: a failed release only delays the next holder.")]
	private async Task ReleaseAsync()
	{
		try
		{
			_ = await _store.InScopeAsync(
				async (store, token) =>
				{
					await new EventSubscriptionRows(store.UnitOfWork, store.Clock).ReleaseAsync(_name, _owner, token).ConfigureAwait(false);
					return true;
				},
				CancellationToken.None).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			LogReleaseFailed(_logger, exception, _name);
		}
	}

	// One poll; returns the wait before the next.
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Any delivery failure goes to the poison policy.")]
	private async Task<TimeSpan> PollOnceAsync(EventStore<TDataEventDomain, TDataEventSnapshot> store, CancellationToken token)
	{
		// Flows into the callbacks below (and ends with this call).
		Delivering.Value = this;
		var rows = new EventSubscriptionRows(store.UnitOfWork, store.Clock);
		DataEventSubscription? subscription = await rows
			.TryAcquireAsync(_name, _owner, _options.LeaseDuration, StartAsync, token)
			.ConfigureAwait(false);
		if (subscription is null)
		{
			// Another instance holds the lease, or the subscription is faulted.
			return _pollingInterval;
		}

		string checkpoint = subscription.Position;
		EventPosition position = EventPosition.Parse(checkpoint);
		int failures = subscription.Failures;
		long leased = store.Clock.GetTimestamp();
		List<GlobalRow<TDataEventDomain>> batch = await store.ReadAllPageAsync(position, _options.BatchSize, token).ConfigureAwait(false);

		// A poll that read events is one span (an empty poll is none).
		Activity? poll = batch.Count == 0 ? null : EventsTelemetry.StartSubscriptionPoll(_name, batch.Count);
		try
		{
			foreach (GlobalRow<TDataEventDomain> row in batch)
			{
				// Disposed or ended (from a callback or not): the batch stops unsaved, so the next holder delivers again what
				// followed the last saved checkpoint (at least once).
				if (token.IsCancellationRequested)
				{
					return _pollingInterval;
				}

				try
				{
					IDomainEvent @event = store.DomainConverter.ConvertDataToEvent(row.Entity);

					// Delivered under the event's correlation, the event as the cause.
					using (EventScopes.Correlation(row.Entity.CorrelationId, row.Entity.KeyId))
					{
						await _onEvent(new EventEnvelope(@event, row.Position), token).ConfigureAwait(false);
					}

					position = row.Position;
					failures = 0;
				}
				catch (Exception exception) when (exception is not OperationCanceledException || !token.IsCancellationRequested)
				{
					// Every log of this failure carries the event.
					using IDisposable? failureScope = EventScopes.Failure(_logger, row.Entity.CorrelationId, row.Entity.KeyId, row.Entity.EventName);
					failures++;
					string error = EventSubscriptionRows.Describe(exception);
					LogDeliveryFailed(_logger, exception, _name, row.Entity.KeyId, failures);
					if (failures < _options.OnError.MaxAttempts)
					{
						if (!await rows.SaveAsync(_name, _owner, checkpoint, position, failures, error, _options.LeaseDuration, token).ConfigureAwait(false))
						{
							LogLeaseLost(_logger, _name);
							return _pollingInterval;
						}

						return Backoff(failures);
					}

					if (!_options.OnError.DeadLetters)
					{
						// The row is faulted only while this instance holds it at the checkpoint it read.
						if (await rows.FaultAsync(_name, _owner, checkpoint, position, failures, error, token).ConfigureAwait(false))
						{
							LogFaulted(_logger, _name, row.Entity.KeyId, failures);
						}
						else
						{
							LogLeaseLost(_logger, _name);
						}

						return _pollingInterval;
					}

					// Throws when the dead letter cannot be written: the poll fails and the event is delivered again.
					await rows.DeadLetterAsync(_name, row.Entity.KeyId, row.Position, error, token).ConfigureAwait(false);
					LogDeadLettered(_logger, _name, row.Entity.KeyId, failures);
					position = row.Position;
					failures = 0;
				}

				// A long batch keeps its lease: once half of it has elapsed, the checkpoint is saved with a renewed lease. A lost
				// lease (another instance owns the row) or a moved checkpoint ends the batch: one instance delivers.
				if (store.Clock.GetElapsedTime(leased) >= _options.LeaseDuration / 2)
				{
					if (!await rows.SaveAsync(_name, _owner, checkpoint, position, failures, lastError: null, _options.LeaseDuration, token).ConfigureAwait(false))
					{
						LogLeaseLost(_logger, _name);
						return _pollingInterval;
					}

					checkpoint = position.ToString();
					leased = store.Clock.GetTimestamp();
				}
			}

			// In its own statement, after the batch: a crash before it delivers the batch again (at least once).
			if (batch.Count > 0
				&& !await rows.SaveAsync(_name, _owner, checkpoint, position, failures, lastError: null, _options.LeaseDuration, token).ConfigureAwait(false))
			{
				LogLeaseLost(_logger, _name);
				return _pollingInterval;
			}

			return batch.Count < _options.BatchSize ? _pollingInterval : TimeSpan.Zero;
		}
		catch (Exception exception)
		{
			EventsTelemetry.Stop(poll, exception);
			poll = null;
			throw;
		}
		finally
		{
			EventsTelemetry.Stop(poll, failure: null);
		}

		Task<EventPosition> StartAsync(CancellationToken cancellationToken) =>
			_startFrom == SubscriptionStartFrom.End ? store.ReadHeadAsync(cancellationToken) : Task.FromResult(EventPosition.Start);
	}

	private TimeSpan Backoff(int failures) =>
		TimeSpan.FromTicks(Math.Min(MaxBackoff.Ticks, _pollingInterval.Ticks * (1L << Math.Min(failures - 1, 16))));

	/// <inheritdoc />
	/// <remarks>Called from the subscription's own callback, it returns at once: the loop waits for that callback, and
	/// ends (releasing the lease) after it. Called from elsewhere, it waits for the delivery in flight, not for the rest
	/// of its batch. Either way the batch is not saved: the next holder delivers it again from the last saved
	/// checkpoint.</remarks>
	public async ValueTask DisposeAsync()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}

		await _cts.CancelAsync().ConfigureAwait(false);
		if (ReferenceEquals(Delivering.Value, this))
		{
			_ = _loop.ContinueWith(
				static (_, cts) => ((CancellationTokenSource)cts!).Dispose(),
				_cts,
				CancellationToken.None,
				TaskContinuationOptions.ExecuteSynchronously,
				TaskScheduler.Default);
			return;
		}

		// The loop never faults: it returns on cancellation, catches everything else, and releases the lease as it ends.
		await _loop.ConfigureAwait(false);
		_cts.Dispose();
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "Subscription {Subscription} failed to poll ({Failures} in a row); retrying in {Delay}")]
	private static partial void LogPollFailed(ILogger logger, Exception exception, string subscription, int failures, TimeSpan delay);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Subscription {Subscription} failed to deliver event {EventId} (attempt {Attempts})")]
	private static partial void LogDeliveryFailed(ILogger logger, Exception exception, string subscription, Guid eventId, int attempts);

	[LoggerMessage(Level = LogLevel.Error, Message = "Subscription {Subscription} dead-lettered event {EventId} after {Attempts} attempts")]
	private static partial void LogDeadLettered(ILogger logger, string subscription, Guid eventId, int attempts);

	[LoggerMessage(Level = LogLevel.Error, Message = "Subscription {Subscription} is faulted at event {EventId} after {Attempts} attempts; resume it with IEventSubscriptionStore.ResumeAsync")]
	private static partial void LogFaulted(ILogger logger, string subscription, Guid eventId, int attempts);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Subscription {Subscription} lost its lease (another instance owns it, or its checkpoint was moved); its batch stops unsaved")]
	private static partial void LogLeaseLost(ILogger logger, string subscription);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Subscription {Subscription} could not release its lease; it expires on its own")]
	private static partial void LogReleaseFailed(ILogger logger, Exception exception, string subscription);
}
