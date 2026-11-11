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
using Microsoft.Extensions.Hosting;

namespace System.Events.IntegrationEvents;

/// <summary>
/// Defines a scheduler capable of performing scheduling operations asynchronously.
/// </summary>
/// <remarks>Implementations of this interface are responsible for scheduling tasks or operations
/// during their lifecycle. The scheduling operation is performed asynchronously to allow for
/// non-blocking execution and improved responsiveness in applications.</remarks>
public interface IScheduler : IDisposable
{
	/// <summary>
	/// Schedules the operation asynchronously.
	/// </summary>
	/// <param name="cancellationToken">Cancels the run, the events in flight included; a cancelled event is released without
	/// counting an attempt.</param>
	/// <param name="stoppingToken">Signals that the host is stopping: from then on the run starts no event (no new partition
	/// key, no next event of a key), lets the events in flight end, and releases the others without counting an attempt.
	/// The caller bounds the wait with <paramref name="cancellationToken"/>
	/// (<see cref="SchedulerOptions.DrainTimeout"/>).</param>
	/// <returns><see langword="true"/> when the run claimed a full batch, or when another worker's claim cut its claim short
	/// (<see cref="OutboxClaim.Contended"/>), so more events may be waiting.</returns>
	Task<bool> ScheduleAsync(CancellationToken cancellationToken = default, CancellationToken stoppingToken = default);

	/// <summary>
	/// Gets the number of consecutive failed runs, reset to zero by the first clean one.
	/// </summary>
	/// <remarks>
	/// Exposed so the host driving the loop can pace itself with <see cref="SchedulerBackoff"/>. A run
	/// can fail without throwing — most of a batch erroring is still a failure — so the host cannot
	/// derive this from exceptions alone: this count is what lets partial failures pace the retries.
	/// </remarks>
	int ConsecutiveFailures { get; }

	/// <summary>
	/// Gets the time the last run found, once its events were published, for the next event waiting for its
	/// <see cref="IIntegrationEvent.NotBefore"/>: the host runs again then when it comes before its next tick.
	/// <see langword="null"/> when none waits, when the last run claimed a full batch (the host runs again at once), did
	/// not run or failed, or when the store does not tell (<see cref="IOutboxStore.GetNextDueOnAsync"/>).
	/// </summary>
	DateTimeOffset? NextDueOn => null;
}

/// <summary>
/// Defines a scheduler service that can be hosted within an application and managed by the application's lifetime.
/// </summary>
/// <remarks>Implementations of this interface combine scheduling capabilities with hosted service lifecycle
/// management, allowing scheduled tasks to be started and stopped in coordination with the application's host. This is
/// typically used in environments such as ASP.NET Core, where background services are managed by the host.</remarks>
public interface IHostedScheduler : IScheduler, IHostedService;
