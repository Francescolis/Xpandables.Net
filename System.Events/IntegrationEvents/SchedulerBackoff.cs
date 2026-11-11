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
using System.Security.Cryptography;

namespace System.Events.IntegrationEvents;

/// <summary>
/// Computes the delay applied after a run of consecutive scheduler failures.
/// </summary>
/// <remarks>
/// <para>The single backoff policy for the scheduler: the hosted service paces its loop with it, from
/// <see cref="SchedulerOptions.BackoffBaseDelayMs"/> and <see cref="SchedulerOptions.BackoffMaxDelayMs"/>, and
/// the outbox and inbox stores compute their retry times with <see cref="GetRetryDelay"/>.</para>
/// <para>The policy is exponential, capped at <see cref="SchedulerOptions.BackoffMaxDelayMs"/>. With
/// <see cref="SchedulerOptions.UseBackoffJitter"/>, the delay is a uniform draw between the base delay and that
/// exponential ceiling, so that a fleet of workers that failed together does not retry together, and never shorter
/// than the base delay.</para>
/// </remarks>
public static class SchedulerBackoff
{
	/// <summary>
	/// Gets the delay before retrying an event after its <paramref name="attempt"/>-th attempt failed:
	/// <paramref name="baseDelay"/> doubled per attempt, capped at <paramref name="maxDelay"/>, without jitter.
	/// </summary>
	/// <param name="attempt">The number of attempts made so far. Zero or less means no delay.</param>
	/// <param name="baseDelay">The delay after the first attempt.</param>
	/// <param name="maxDelay">The longest delay.</param>
	/// <returns>The delay before the next attempt.</returns>
	public static TimeSpan GetRetryDelay(int attempt, TimeSpan baseDelay, TimeSpan maxDelay)
	{
		if (attempt <= 0)
		{
			return TimeSpan.Zero;
		}

		double delayMs = baseDelay.TotalMilliseconds * Math.Pow(2, Math.Min(attempt - 1, 20));
		return TimeSpan.FromMilliseconds(Math.Min(delayMs, maxDelay.TotalMilliseconds));
	}

	/// <summary>
	/// Spreads <paramref name="delay"/> uniformly over ±20 %, so that events that failed together are not retried together.
	/// </summary>
	/// <param name="delay">The delay.</param>
	/// <returns>A delay between 80 % and 120 % of <paramref name="delay"/>; zero or less is returned as it is.</returns>
	public static TimeSpan Jitter(TimeSpan delay) =>
		delay <= TimeSpan.Zero
			? delay
			: TimeSpan.FromTicks((long)(delay.Ticks * (0.8 + (RandomNumberGenerator.GetInt32(0, 401) / 1000.0))));

	/// <summary>
	/// Gets the delay to apply before the next attempt.
	/// </summary>
	/// <param name="consecutiveFailures">The number of consecutive failures observed. Zero means no backoff.</param>
	/// <param name="options">The scheduler options supplying the base and maximum delay.</param>
	/// <returns>The delay to wait, or <see cref="TimeSpan.Zero"/> when there is nothing to back off from.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="options"/> is null.</exception>
	public static TimeSpan GetDelay(int consecutiveFailures, SchedulerOptions options)
	{
		ArgumentNullException.ThrowIfNull(options);

		double baseDelayMs = options.BackoffBaseDelayMs;
		TimeSpan ceiling = GetRetryDelay(
			consecutiveFailures,
			TimeSpan.FromMilliseconds(baseDelayMs),
			TimeSpan.FromMilliseconds(options.BackoffMaxDelayMs));

		if (!options.UseBackoffJitter)
		{
			return ceiling;
		}

		// Uniform over [base, ceiling]: never below the base delay, so jitter cannot turn a backoff into a busy retry.
		double ceilingMs = ceiling.TotalMilliseconds;
		double floorMs = Math.Min(baseDelayMs, ceilingMs);
		double spreadMs = ceilingMs - floorMs;

		if (spreadMs <= 1)
		{
			return ceiling;
		}

		// RandomNumberGenerator.GetInt32 is unbiased: a '% maxValue' reduction would skew the
		// distribution toward the low end.
		double jitterMs = RandomNumberGenerator.GetInt32((int)Math.Min(spreadMs, int.MaxValue));

		return TimeSpan.FromMilliseconds(floorMs + jitterMs);
	}
}
