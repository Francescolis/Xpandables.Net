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
using System.Diagnostics.CodeAnalysis;

namespace System.Data;

/// <summary>
/// How the scopes of a database retry a transient failure (<see cref="SqlDialectDefinition.IsTransient"/>): a command run
/// outside a transaction, and the transaction of <see cref="IDataUnitOfWork.ExecuteInTransactionAsync"/>. Set with
/// <c>DataBuilder.ConfigureRetry</c>.
/// </summary>
public sealed class DataRetryOptions
{
	private int _maxRetries = 3;
	private TimeSpan _baseDelay = TimeSpan.FromMilliseconds(100);

	/// <summary>Gets or sets whether transient failures are retried. Defaults to <see langword="true"/>.</summary>
	public bool Enabled { get; set; } = true;

	/// <summary>Gets or sets how many times a failed attempt is run again. Defaults to 3.</summary>
	/// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
	public int MaxRetries
	{
		get => _maxRetries;
		set => _maxRetries = value < 0 ? throw new ArgumentOutOfRangeException(nameof(value), value, "The retry count cannot be negative.") : value;
	}

	/// <summary>
	/// Gets or sets the delay before the first retry; each next one doubles it, with ±20 % jitter so concurrent callers do
	/// not retry in step. Defaults to 100 ms.
	/// </summary>
	/// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
	public TimeSpan BaseDelay
	{
		get => _baseDelay;
		set => _baseDelay = value < TimeSpan.Zero ? throw new ArgumentOutOfRangeException(nameof(value), value, "The retry delay cannot be negative.") : value;
	}

	/// <summary>The delay before retry <paramref name="retry"/> (1 for the first), at most <see cref="int.MaxValue"/> milliseconds (what a timer waits).</summary>
	[SuppressMessage("Security", "CA5394:Do not use insecure randomness", Justification = "Jitter spreads concurrent retries; it protects nothing.")]
	internal TimeSpan Delay(int retry) =>
		TimeSpan.FromTicks((long)Math.Min(
			_baseDelay.Ticks * Math.Pow(2, retry - 1) * (0.8 + (Random.Shared.NextDouble() * 0.4)),
			int.MaxValue * TimeSpan.TicksPerMillisecond));

	internal void CopyTo(DataRetryOptions target)
	{
		target.Enabled = Enabled;
		target.MaxRetries = MaxRetries;
		target.BaseDelay = BaseDelay;
	}
}
