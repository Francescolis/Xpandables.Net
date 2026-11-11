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
using System.Globalization;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace System.Events.IntegrationEvents;

/// <summary>
/// Reports the outbox scheduler's state to the health-check system.
/// </summary>
/// <remarks>
/// <para>Backs <see cref="SchedulerOptions.EnableHealthChecks"/>.
/// Health is derived from <see cref="IScheduler.ConsecutiveFailures"/>: a scheduler that keeps failing is
/// not delivering integration events, which is invisible from the outside because the process stays up
/// and keeps serving requests.</para>
/// <para>With <see cref="SchedulerOptions.EnableHealthChecks"/> disabled the check always reports
/// healthy, so the endpoint can stay registered without scheduler state affecting readiness.</para>
/// <para>When a scope factory is available, the check also reads the outbox: while it holds parked events, while its
/// oldest deliverable event waits longer than <see cref="SchedulerHealthOptions.MaxPendingAge"/>, or while an
/// all-streams subscription is faulted, a scheduler whose runs succeed is reported degraded.</para>
/// </remarks>
/// <param name="scheduler">The scheduler to report on.</param>
/// <param name="options">The scheduler options supplying the thresholds.</param>
/// <param name="scopeFactory">The factory for the scope the outbox (and the subscription store, when one is registered) is
/// resolved from; without it, only the runs are reported.</param>
/// <param name="healthOptions">The pending-age threshold; the defaults when <see langword="null"/>.</param>
/// <param name="timeProvider">The clock the pending age is measured with; <see cref="TimeProvider.System"/> when
/// <see langword="null"/>.</param>
public sealed class SchedulerHealthCheck(
	IScheduler scheduler,
	IOptionsMonitor<SchedulerOptions> options,
	IServiceScopeFactory? scopeFactory = null,
	IOptionsMonitor<SchedulerHealthOptions>? healthOptions = null,
	TimeProvider? timeProvider = null) : IHealthCheck
{
	private static readonly SchedulerHealthOptions DefaultHealthOptions = new();
	private readonly IScheduler _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
	private readonly IOptionsMonitor<SchedulerOptions> _options = options ?? throw new ArgumentNullException(nameof(options));
	private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;

	/// <inheritdoc />
	public async Task<HealthCheckResult> CheckHealthAsync(
		HealthCheckContext context,
		CancellationToken cancellationToken = default)
	{
		SchedulerOptions current = _options.CurrentValue;

		if (!current.EnableHealthChecks)
		{
			return HealthCheckResult.Healthy("Scheduler health reporting is disabled.");
		}

		if (!current.IsEventSchedulerEnabled)
		{
			return HealthCheckResult.Healthy("Scheduler is disabled.");
		}

		int failures = _scheduler.ConsecutiveFailures;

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

		return await CheckOutboxAsync(current, data, cancellationToken).ConfigureAwait(false);
	}

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A health check reports a failure; it does not throw.")]
	private async Task<HealthCheckResult> CheckOutboxAsync(
		SchedulerOptions current,
		Dictionary<string, object> data,
		CancellationToken cancellationToken)
	{
		if (scopeFactory is null)
		{
			return HealthCheckResult.Healthy("Scheduler is processing normally.", data);
		}

		AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
		await using (scope.ConfigureAwait(false))
		{
			var degraded = new List<string>();
			try
			{
				IOutboxStore outbox = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
				int maxAttempts = (int)Math.Min(int.MaxValue, current.MaxSchedulerRetries);

				long parked = await outbox.CountParkedAsync(maxAttempts, cancellationToken).ConfigureAwait(false);
				data["parkedEvents"] = parked;
				if (parked > 0)
				{
					degraded.Add(string.Create(CultureInfo.InvariantCulture,
						$"{parked} integration event(s) failed {current.MaxSchedulerRetries} times and are parked; they are not retried"));
				}

				if (await outbox.GetOldestPendingDueOnAsync(maxAttempts, cancellationToken).ConfigureAwait(false) is { } dueOn)
				{
					TimeSpan age = _clock.GetUtcNow() - dueOn;
					TimeSpan maxAge = (healthOptions?.CurrentValue ?? DefaultHealthOptions).MaxPendingAge;
					data["oldestPendingAgeSeconds"] = age.TotalSeconds;
					if (age > maxAge)
					{
						degraded.Add(string.Create(CultureInfo.InvariantCulture,
							$"an integration event has waited {age.TotalSeconds:0} s for delivery, more than {maxAge.TotalSeconds:0} s"));
					}
				}
			}
			catch (Exception exception) when (exception is not OperationCanceledException)
			{
				return HealthCheckResult.Degraded("The outbox could not be read.", exception, data);
			}

			try
			{
				if (scope.ServiceProvider.GetService<IEventSubscriptionStore>() is { } subscriptions)
				{
					string[] faulted = [.. (await subscriptions.ListAsync(cancellationToken).ConfigureAwait(false))
						.Where(static subscription => subscription.Status == EventSubscriptionStatus.Faulted)
						.Select(static subscription => subscription.Name)];
					if (faulted.Length > 0)
					{
						data["faultedSubscriptions"] = string.Join(", ", faulted);
						degraded.Add($"subscription(s) {string.Join(", ", faulted)} are faulted");
					}
				}
			}
			catch (Exception exception) when (exception is not OperationCanceledException)
			{
				return HealthCheckResult.Degraded("The event subscriptions could not be read.", exception, data);
			}

			return degraded.Count > 0
				? HealthCheckResult.Degraded(string.Join("; ", degraded) + ".", data: data)
				: HealthCheckResult.Healthy("Scheduler is processing normally.", data);
		}
	}
}
