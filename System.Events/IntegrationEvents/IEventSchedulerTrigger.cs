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
/// In-process wake signal that lets an outbox writer (e.g. <see cref="Domain.AggregateStore{TAggregate}"/>)
/// notify a waiting <see cref="IHostedScheduler"/> that new integration events were just committed, so they
/// can be dispatched immediately instead of waiting for the next periodic poll.
/// </summary>
/// <remarks>
/// This exists purely to close the read-after-write race between a command that commits outbox rows and a
/// near-immediate subsequent read of a projection that only gets updated once <see cref="IScheduler.ScheduleAsync"/>
/// runs. The periodic timer in <see cref="HostedScheduler"/> remains the source of truth for delivery — it still
/// runs on its configured frequency regardless of signals, so crash recovery, missed signals, and multi-instance
/// catch-up are unaffected. <see cref="Signal"/> only shortens the common-case, same-process latency from "up to
/// one polling interval" to "near-immediate".
/// </remarks>
public interface IEventSchedulerTrigger
{
	/// <summary>
	/// Wakes up a waiting <see cref="IHostedScheduler"/>, if any, so it processes the outbox immediately on its
	/// next iteration rather than waiting for the next timer tick. Safe to call from any thread, at any
	/// frequency — multiple signals raised before they're observed collapse into a single wake-up (the trigger
	/// only ever needs to convey "there is work", never "how much" or "how many times").
	/// </summary>
	void Signal();

	/// <summary>
	/// Waits until <see cref="Signal"/> is called.
	/// </summary>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the wait.</param>
	/// <returns>A task that completes once a signal has been observed.</returns>
	Task WaitAsync(CancellationToken cancellationToken = default);
}
