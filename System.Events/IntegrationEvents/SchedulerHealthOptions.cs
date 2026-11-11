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
/// Thresholds of <see cref="SchedulerHealthCheck"/> beyond the scheduler's runs.
/// </summary>
public sealed record SchedulerHealthOptions
{
	/// <summary>
	/// Gets or sets how long the oldest deliverable outbox event may wait before the health check reports
	/// <c>Degraded</c>: the relay is not keeping up, or a key is held back. The default is 5 minutes.
	/// </summary>
	public TimeSpan MaxPendingAge { get; set; } = TimeSpan.FromMinutes(5);
}
