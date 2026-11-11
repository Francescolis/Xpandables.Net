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
namespace System.Handlers;

/// <summary>
/// Marker interface for a command that runs at most once per key: a second request with the same
/// <see cref="IdempotencyKey"/> returns the response the first one stored, without running the handler.
/// </summary>
/// <remarks>The idempotency behavior of Xpandables.AspNetCore.Net serves void and response requests that also
/// implement <c>IRequiresDataUnitOfWork</c>: the response is stored in the transaction of the handler's writes.
/// Declare <see cref="IdempotencyKey"/> settable — <c>{ get; init; }</c> on a record, <c>{ get; set; }</c> otherwise —
/// to have the endpoint filter of Xpandables.AspNetCore.Net read it from the <c>Idempotency-Key</c> header.</remarks>
public interface IIdempotentRequest
{
	/// <summary>Gets the key, chosen by the client, that identifies one execution of the command: 1 to 200 visible
	/// ASCII characters.</summary>
	string IdempotencyKey { get; }
}
