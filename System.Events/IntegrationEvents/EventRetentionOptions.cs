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
using System.ComponentModel.DataAnnotations;

namespace System.Events.IntegrationEvents;

/// <summary>
/// Options of the retention purge (<see cref="EventRetentionService"/>): how long settled rows are kept, and how the purge
/// runs. A <see langword="null"/> retention keeps the rows.
/// </summary>
public sealed record EventRetentionOptions
{
	/// <summary>Gets or sets how long a delivered outbox event (<c>PROCESSED</c>) is kept after its delivery. The default
	/// is 7 days.</summary>
	public TimeSpan? OutboxProcessed { get; set; } = TimeSpan.FromDays(7);

	/// <summary>Gets or sets how long a processed inbox receipt is kept: a redelivery after it is gone runs the consumer
	/// again. The default is 30 days.</summary>
	public TimeSpan? InboxProcessed { get; set; } = TimeSpan.FromDays(30);

	/// <summary>Gets or sets how long a dead letter of an all-streams subscription is kept. The default is 30 days.</summary>
	public TimeSpan? SubscriptionDeadLetters { get; set; } = TimeSpan.FromDays(30);

	/// <summary>Gets or sets whether the command idempotency entries whose expiry passed are purged (the purge is
	/// registered with the idempotency store of Xpandables.AspNetCore.Net). The default is <see langword="true"/>.</summary>
	public bool IdempotencyEntries { get; set; } = true;

	/// <summary>Gets or sets how often the purge runs. The default is 1 hour.</summary>
	public TimeSpan Interval { get; set; } = TimeSpan.FromHours(1);

	/// <summary>Gets or sets the most rows one delete removes. The default is 1 000.</summary>
	[Range(1, 10_000)]
	public int BatchSize { get; set; } = 1_000;

	/// <summary>Gets or sets the pause between two deletes, which leaves the tables to the application. The default is 1
	/// second.</summary>
	public TimeSpan Pause { get; set; } = TimeSpan.FromSeconds(1);
}
