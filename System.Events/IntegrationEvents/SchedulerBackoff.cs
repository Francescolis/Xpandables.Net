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
/// <para>The single backoff policy for the scheduler. There were previously two: one inside the scheduler
/// that read <see cref="SchedulerOptions.BackoffBaseDelayMs"/> and
/// <see cref="SchedulerOptions.BackoffMaxDelayMs"/> but only logged its result, and one in the hosted
/// service that actually paced the loop using hardcoded constants. The settings were therefore
/// unreachable and the real behaviour untunable.</para>
/// <para>The policy is exponential with full jitter, capped at
/// <see cref="SchedulerOptions.BackoffMaxDelayMs"/>. Full jitter — a uniform draw over the whole interval
/// rather than a fixed fraction added to it — is what prevents a fleet of workers that failed together
/// from retrying together, which is the failure mode backoff exists to avoid.</para>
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
	/// Gets the delay to apply before the next attempt.
	/// </summary>
	/// <param name="consecutiveFailures">The number of consecutive failures observed. Zero means no backoff.</param>
	/// <param name="options">The scheduler options supplying the base and maximum delay.</param>
	/// <returns>The delay to wait, or <see cref="TimeSpan.Zero"/> when there is nothing to back off from.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="options"/> is null.</exception>
	public static TimeSpan GetDelay(int consecutiveFailures, SchedulerOptions options)
	{
		ArgumentNullException.ThrowIfNull(options);

		if (consecutiveFailures <= 0)
		{
			return TimeSpan.Zero;
		}

		double baseDelayMs = options.BackoffBaseDelayMs;
		double maxDelayMs = options.BackoffMaxDelayMs;

		// The shift is bounded before it is applied. Letting the exponent grow with the failure count
		// overflows to infinity, and while Math.Min would still clamp the result, relying on that
		// hides the intent.
		int exponent = Math.Min(consecutiveFailures - 1, 20);
		double ceilingMs = Math.Min(baseDelayMs * Math.Pow(2, exponent), maxDelayMs);

		if (!options.UseBackoffJitter)
		{
			return TimeSpan.FromMilliseconds(ceilingMs);
		}

		// Full jitter: uniform over [base, ceiling]. Never below the base delay, so jitter cannot
		// turn a backoff into a busy retry.
		double floorMs = Math.Min(baseDelayMs, ceilingMs);
		double spreadMs = ceilingMs - floorMs;

		if (spreadMs <= 1)
		{
			return TimeSpan.FromMilliseconds(ceilingMs);
		}

		// RandomNumberGenerator.GetInt32 is unbiased; the previous '% maxValue' skewed the
		// distribution toward the low end and allocated a generator per call.
		double jitterMs = RandomNumberGenerator.GetInt32((int)Math.Min(spreadMs, int.MaxValue));

		return TimeSpan.FromMilliseconds(floorMs + jitterMs);
	}
}
