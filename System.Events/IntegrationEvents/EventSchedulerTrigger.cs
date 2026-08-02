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

namespace System.Events.IntegrationEvents;

/// <summary>
/// Default <see cref="IEventSchedulerTrigger"/> implementation, backed by a binary
/// <see cref="SemaphoreSlim"/>. Registered as a singleton — one instance is shared by every writer
/// (<see cref="Domain.AggregateStore{TAggregate}"/>) and the single <see cref="HostedScheduler"/> in the process.
/// </summary>
public sealed class EventSchedulerTrigger : IEventSchedulerTrigger, IDisposable
{
	private readonly SemaphoreSlim _signal = new(0, 1);

	/// <inheritdoc/>
	public void Signal()
	{
		// Coalesce bursts: if a signal is already pending (not yet observed by WaitAsync), there is
		// nothing more to convey — the scheduler will process everything available once it wakes,
		// not just what triggered this particular call.
		if (_signal.CurrentCount == 0)
		{
			try
			{
				_signal.Release();
			}
			catch (SemaphoreFullException)
			{
				// Lost the race against a concurrent Signal() that released first — already signaled.
			}
			catch (ObjectDisposedException)
			{
				// Trigger disposed during host shutdown — nothing left to wake.
			}
		}
	}

	/// <inheritdoc/>
	public Task WaitAsync(CancellationToken cancellationToken = default) =>
		_signal.WaitAsync(cancellationToken);

	/// <inheritdoc/>
	public void Dispose() => _signal.Dispose();
}
