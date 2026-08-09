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
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace System.Events.IntegrationEvents;

/// <summary>
/// Reports the outbox scheduler's state to the health-check system.
/// </summary>
/// <remarks>
/// <para>Backs <see cref="SchedulerOptions.EnableHealthChecks"/>, which previously configured nothing.
/// Health is derived from <see cref="IScheduler.ConsecutiveFailures"/>: a scheduler that keeps failing is
/// not delivering integration events, which is invisible from the outside because the process stays up
/// and keeps serving requests.</para>
/// <para>With <see cref="SchedulerOptions.EnableHealthChecks"/> disabled the check always reports
/// healthy, so the endpoint can stay registered without scheduler state affecting readiness.</para>
/// </remarks>
/// <param name="scheduler">The scheduler to report on.</param>
/// <param name="options">The scheduler options supplying the thresholds.</param>
public sealed class SchedulerHealthCheck(
	IScheduler scheduler,
	IOptionsMonitor<SchedulerOptions> options) : IHealthCheck
{
	/// <inheritdoc />
	public Task<HealthCheckResult> CheckHealthAsync(
		HealthCheckContext context,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(scheduler);
		ArgumentNullException.ThrowIfNull(options);

		SchedulerOptions current = options.CurrentValue;

		if (!current.EnableHealthChecks)
		{
			return Task.FromResult(HealthCheckResult.Healthy("Scheduler health reporting is disabled."));
		}

		if (!current.IsEventSchedulerEnabled)
		{
			return Task.FromResult(HealthCheckResult.Healthy("Scheduler is disabled."));
		}

		int failures = scheduler.ConsecutiveFailures;

		var data = new Dictionary<string, object>(StringComparer.Ordinal)
		{
			["consecutiveFailures"] = failures,
			["unhealthyAfter"] = current.UnhealthyAfterConsecutiveFailures
		};

		if (failures == 0)
		{
			return Task.FromResult(HealthCheckResult.Healthy("Scheduler is processing normally.", data));
		}

		if (failures < current.UnhealthyAfterConsecutiveFailures)
		{
			return Task.FromResult(HealthCheckResult.Degraded(
				$"Scheduler has failed {failures} consecutive run(s) and is backing off.",
				data: data));
		}

		return Task.FromResult(HealthCheckResult.Unhealthy(
			$"Scheduler has failed {failures} consecutive run(s); integration events are not being delivered.",
			data: data));
	}
}
