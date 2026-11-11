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
/// One kind of settled rows the retention purge deletes (<see cref="EventRetentionService"/>): delivered outbox events,
/// processed inbox receipts, subscription dead letters, expired idempotency entries. Register an implementation as a
/// scoped <see cref="IRetentionPurge"/> to purge rows of your own on the same schedule, under the same lease.
/// </summary>
public interface IRetentionPurge
{
	/// <summary>Gets the name of the rows it deletes, for the logs.</summary>
	string Name { get; }

	/// <summary>Deletes at most <paramref name="batchSize"/> rows due for deletion.</summary>
	/// <param name="batchSize">The most rows to delete.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>The rows deleted; fewer than <paramref name="batchSize"/> when no more are due.</returns>
	Task<int> PurgeAsync(int batchSize, CancellationToken cancellationToken = default);
}
