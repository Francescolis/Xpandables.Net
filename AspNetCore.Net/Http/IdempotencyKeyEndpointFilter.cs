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
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Handlers;
using System.Net;
using System.Results;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Reads the <c>Idempotency-Key</c> header into each <see cref="IIdempotentRequest"/> argument whose type declares a
/// settable <see cref="IIdempotentRequest.IdempotencyKey"/>, through the setter the generated handler registration
/// writes for it (<c>AddXIdempotencyKey</c>). Add it with <c>WithXIdempotencySupport()</c>.
/// </summary>
/// <remarks>
/// <para>For such an argument, a missing header, more than one value, or a value that is not 1 to 200 visible ASCII
/// characters is answered 400 with problem details, and the endpoint does not run. One header value is one key, commas
/// included: <c>Idempotency-Key: a,b</c> is the key <c>a,b</c>.</para>
/// <para>The setter is looked up by the argument's exact type: an argument whose type has no setter — a subtype of a
/// registered request type included — is left as it is and keeps the key it computes itself.</para>
/// <para>Add the filter before <c>WithXValidationSupport()</c>: endpoint filters run in the order they are added, so
/// the validation then sees the request with its key.</para>
/// </remarks>
public sealed class IdempotencyKeyEndpointFilter : IEndpointFilter
{
	/// <summary>The request header that carries the key.</summary>
	public const string HeaderName = IdempotencyKeys.Header;

	/// <inheritdoc/>
	public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(next);

		// Parameter binding failed (the framework set the status and runs the filters without the handler): the
		// arguments may be partly bound, and a missing header must not hide the failure; the result filter writes it.
		if (context.HttpContext.Response.StatusCode >= StatusCodes.Status400BadRequest)
		{
			return next(context);
		}

		IList<object?> arguments = context.Arguments;
		IdempotencyKeySetters? setters = null;

		for (int index = 0; index < arguments.Count; index++)
		{
			if (arguments[index] is not IIdempotentRequest request)
			{
				continue;
			}

			setters ??= context.HttpContext.RequestServices.GetService<IdempotencyKeySetters>();
			if (setters is null || !setters.TryGet(request.GetType(), out Func<object, string, object>? setKey))
			{
				continue;
			}

			StringValues values = context.HttpContext.Request.Headers[HeaderName];
			if (values.Count != 1 || !IdempotencyKeys.IsValid(values[0]))
			{
				return ValueTask.FromResult<object?>(new ResultFailureHttpResult(
					Result.Failure(HttpStatusCode.BadRequest).WithError(HeaderName, IdempotencyKeys.InvalidMessage)));
			}

			arguments[index] = setKey(request, values[0]!);
		}

		return next(context);
	}
}

/// <summary>Sets the key of one request type: the generated <c>request with { IdempotencyKey = key }</c>.</summary>
/// <param name="RequestType">The request type.</param>
/// <param name="Set">Returns the request with the key.</param>
internal sealed record IdempotencyKeySetter(Type RequestType, Func<object, string, object> Set);

/// <summary>The key setters of the container, by request type (a singleton).</summary>
/// <param name="setters">The registered setters.</param>
internal sealed class IdempotencyKeySetters(IEnumerable<IdempotencyKeySetter> setters)
{
	private readonly FrozenDictionary<Type, Func<object, string, object>> _setters =
		setters.ToFrozenDictionary(static setter => setter.RequestType, static setter => setter.Set);

	/// <summary>Gets the setter of a request type, when one is registered.</summary>
	public bool TryGet(Type requestType, [NotNullWhen(true)] out Func<object, string, object>? setKey) =>
		_setters.TryGetValue(requestType, out setKey);
}
