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
/// Marker interface for a command that commits at most once per key and scope: a request repeating a stored
/// <see cref="IdempotencyKey"/> returns the stored response without running the handler.
/// </summary>
/// <remarks>
/// <para>The idempotency behavior of Xpandables.AspNetCore.Net serves void and response requests that also implement
/// <c>IRequiresDataUnitOfWork</c>: the response is stored in the transaction of the handler's writes. A concurrent
/// duplicate — a client retrying while its first request still runs — runs its handler too, and only its database
/// writes are rolled back (409 Conflict): keep side effects outside the database (a payment API, an e-mail) in the
/// transaction, through the outbox, so that they leave with the commit.</para>
/// <para>Declare <see cref="IdempotencyKey"/> settable (an accessible <c>set</c>, or an accessible <c>init</c> on a
/// record) to have the endpoint filter of Xpandables.AspNetCore.Net read it from the <c>Idempotency-Key</c> header;
/// another key (an <c>init</c> on a class, a <c>private set</c>) gets no setter: the request carries the key it sets
/// itself, and an empty one is refused with 400.</para>
/// </remarks>
public interface IIdempotentRequest
{
	/// <summary>Gets the key, chosen by the client, that identifies one execution of the command: 1 to 200 visible
	/// ASCII characters.</summary>
	string IdempotencyKey { get; }

	/// <summary>
	/// Gets the scope of <see cref="IdempotencyKey"/>: <see langword="null"/> (the default) when one key space serves
	/// every caller; the caller's identity — a user id, a tenant id — when callers choose their keys independently, so
	/// that a caller is never answered with the response stored for another caller's key. Entries are keyed by request
	/// type, scope and key; a scope is 1 to 200 visible ASCII characters, as the key is. The application sets it from
	/// the authenticated user and never binds it from the request: a scope the body carries lets a caller name another
	/// tenant and receive its stored response, so an implementing property is marked <c>[JsonIgnore]</c>.
	/// </summary>
	string? IdempotencyScope => null;
}
