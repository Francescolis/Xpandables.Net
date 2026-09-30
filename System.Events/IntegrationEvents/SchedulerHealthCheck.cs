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
using Microsoft.Extensions.DependencyInjection;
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
/// <para>When a scope factory is available, the check also asks the outbox for its parked events (those that failed
/// <see cref="SchedulerOptions.MaxSchedulerRetries"/> times): while there are any, a scheduler whose runs succeed is
/// reported degraded, since those events will never be delivered without intervention.</para>
/// <param name="scheduler">The scheduler to report on.</param>
/// <param name="options">The scheduler options supplying the thresholds.</param>
/// <param name="scopeFactory">The factory for the scope the outbox is resolved from; without it, parked events are not
/// reported.</param>
public sealed class SchedulerHealthCheck(
	IScheduler scheduler,
	IOptionsMonitor<SchedulerOptions> options,
	IServiceScopeFactory? scopeFactory = null) : IHealthCheck
{
	/// <inheritdoc />
	public async Task<HealthCheckResult> CheckHealthAsync(
		HealthCheckContext context,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(scheduler);
		ArgumentNullException.ThrowIfNull(options);

		SchedulerOptions current = options.CurrentValue;

		if (!current.EnableHealthChecks)
		{
			return HealthCheckResult.Healthy("Scheduler health reporting is disabled.");
		}

		if (!current.IsEventSchedulerEnabled)
		{
			return HealthCheckResult.Healthy("Scheduler is disabled.");
		}

		int failures = scheduler.ConsecutiveFailures;

		var data = new Dictionary<string, object>(StringComparer.Ordinal)
		{
			["consecutiveFailures"] = failures,
			["unhealthyAfter"] = current.UnhealthyAfterConsecutiveFailures
		};

		if (failures >= current.UnhealthyAfterConsecutiveFailures)
		{
			return HealthCheckResult.Unhealthy(
				$"Scheduler has failed {failures} consecutive run(s); integration events are not being delivered.",
				data: data);
		}

		if (failures > 0)
		{
			return HealthCheckResult.Degraded(
				$"Scheduler has failed {failures} consecutive run(s) and is backing off.",
				data: data);
		}

		return await CheckParkedAsync(current, data, cancellationToken).ConfigureAwait(false);
	}

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A health check reports a failure; it does not throw.")]
	private async Task<HealthCheckResult> CheckParkedAsync(
		SchedulerOptions current,
		Dictionary<string, object> data,
		CancellationToken cancellationToken)
	{
		if (scopeFactory is null)
		{
			return HealthCheckResult.Healthy("Scheduler is processing normally.", data);
		}

		try
		{
			AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
			await using (scope.ConfigureAwait(false))
			{
				long? parked = await scope.ServiceProvider
					.GetRequiredService<IOutboxStore>()
					.CountParkedAsync((int)current.MaxSchedulerRetries, cancellationToken)
					.ConfigureAwait(false);

				if (parked is not { } count)
				{
					return HealthCheckResult.Healthy("Scheduler is processing normally.", data);
				}

				data["parkedEvents"] = count;
				return count > 0
					? HealthCheckResult.Degraded(
						$"{count} integration event(s) failed {current.MaxSchedulerRetries} times and are parked; they are not retried.",
						data: data)
					: HealthCheckResult.Healthy("Scheduler is processing normally.", data);
			}
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			return HealthCheckResult.Degraded("The parked integration events could not be counted.", exception, data);
		}
	}
}
