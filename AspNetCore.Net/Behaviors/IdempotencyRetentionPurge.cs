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
#pragma warning disable IDE0130 // Namespace does not match folder structure
using System.Events.IntegrationEvents;

using Microsoft.Extensions.Options;

namespace System.Handlers;

/// <summary>
/// Deletes the idempotency entries whose expiry passed, for the events' retention purge
/// (<see cref="EventRetentionService"/>), through the registered <see cref="IIdempotencyStore"/>, unless
/// <see cref="EventRetentionOptions.IdempotencyEntries"/> is off.
/// </summary>
/// <remarks>Scoped: the retention service resolves it, with the store and its unit of work, in the scope of one run. The
/// store compares the expiry with its own clock, as it wrote it.</remarks>
/// <param name="store">The idempotency store of the run's scope.</param>
/// <param name="options">The retention options.</param>
internal sealed class IdempotencyRetentionPurge(IIdempotencyStore store, IOptionsMonitor<EventRetentionOptions> options) : IRetentionPurge
{
	public string Name => "expired idempotency entries";

	public async Task<int> PurgeAsync(int batchSize, CancellationToken cancellationToken = default) =>
		options.CurrentValue.IdempotencyEntries
			? await store.PurgeExpiredAsync(batchSize, cancellationToken).ConfigureAwait(false)
			: 0;
}
