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
using System.Events.DomainEvents;

using Microsoft.Extensions.Logging;

namespace System.Events.Data;

/// <summary>
/// A polling subscription: reads the events after the last delivered position, hands them to the callback in order, and
/// waits for the polling interval when there is nothing new.
/// </summary>
/// <remarks>A failing poll or callback is logged and retried after a backoff (the polling interval doubled per
/// consecutive failure, at most 30 seconds); only disposal ends the loop. The position advances only past a delivered
/// event, so a failing callback sees the same event again.</remarks>
/// <typeparam name="TEntity">The domain event entity type.</typeparam>
internal sealed partial class PollingSubscription<TEntity> : IAsyncDisposable
	where TEntity : class, IDataEventDomain
{
	private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

	private readonly Func<long, CancellationToken, Task<List<TEntity>>> _fetch;
	private readonly Func<TEntity, long> _position;
	private readonly Func<IDomainEvent, ValueTask> _onEvent;
	private readonly IEventConverter<TEntity, IDomainEvent> _converter;
	private readonly TimeSpan _pollingInterval;
	private readonly ILogger _logger;
	private readonly CancellationTokenSource _cts;
	private readonly Task _loop;
	private int _disposed;

	/// <param name="lastPosition">The position of the last delivered event (the first delivered is after it).</param>
	/// <param name="fetch">Reads the next batch of events after a position.</param>
	/// <param name="position">The position of an event.</param>
	/// <param name="onEvent">The callback.</param>
	/// <param name="converter">The converter from entity to event.</param>
	/// <param name="pollingInterval">The wait when there is nothing new.</param>
	/// <param name="logger">The logger for failures.</param>
	/// <param name="cancellationToken">Ends the subscription.</param>
	public PollingSubscription(
		long lastPosition,
		Func<long, CancellationToken, Task<List<TEntity>>> fetch,
		Func<TEntity, long> position,
		Func<IDomainEvent, ValueTask> onEvent,
		IEventConverter<TEntity, IDomainEvent> converter,
		TimeSpan pollingInterval,
		ILogger logger,
		CancellationToken cancellationToken)
	{
		_fetch = fetch;
		_position = position;
		_onEvent = onEvent ?? throw new ArgumentNullException(nameof(onEvent));
		_converter = converter ?? throw new ArgumentNullException(nameof(converter));
		_pollingInterval = pollingInterval > TimeSpan.Zero ? pollingInterval : TimeSpan.FromMilliseconds(1);
		_logger = logger;
		_cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		_loop = RunAsync(lastPosition);
	}

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A subscription outlives any one failure: it logs and retries until disposed.")]
	private async Task RunAsync(long last)
	{
		// Leaves the constructor before the first poll.
		await Task.Yield();

		CancellationToken token = _cts.Token;
		int failures = 0;

		while (!token.IsCancellationRequested)
		{
			TimeSpan wait;
			try
			{
				List<TEntity> batch = await _fetch(last, token).ConfigureAwait(false);
				foreach (TEntity entity in batch)
				{
					await _onEvent(_converter.ConvertDataToEvent(entity)).ConfigureAwait(false);
					last = _position(entity);
				}

				failures = 0;
				wait = batch.Count == 0 ? _pollingInterval : TimeSpan.Zero;
			}
			catch (OperationCanceledException) when (token.IsCancellationRequested)
			{
				return;
			}
			catch (Exception exception)
			{
				failures++;
				wait = TimeSpan.FromTicks(Math.Min(MaxBackoff.Ticks, _pollingInterval.Ticks * (1L << Math.Min(failures - 1, 16))));
				LogPollFailed(_logger, exception, last, failures, wait);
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

	/// <inheritdoc />
	public async ValueTask DisposeAsync()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}

		await _cts.CancelAsync().ConfigureAwait(false);

		// The loop never faults: it returns on cancellation and catches everything else.
		await _loop.ConfigureAwait(false);
		_cts.Dispose();
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "Event subscription failed after position {Position} ({Failures} in a row); retrying in {Delay}")]
	private static partial void LogPollFailed(ILogger logger, Exception exception, long position, int failures, TimeSpan delay);
}
