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
/// Declare <see cref="IdempotencyKey"/> settable (an accessible <c>set</c>, or an accessible <c>init</c> on a record)
/// to have the endpoint filter of Xpandables.AspNetCore.Net read it from the <c>Idempotency-Key</c> header; another
/// key (an <c>init</c> on a class, a <c>private set</c>) gets no setter: the request carries the key it sets itself,
/// and an empty one is refused with 400.</remarks>
public interface IIdempotentRequest
{
	/// <summary>Gets the key, chosen by the client, that identifies one execution of the command: 1 to 200 visible
	/// ASCII characters.</summary>
	string IdempotencyKey { get; }
}
