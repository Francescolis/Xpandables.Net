/*******************************************************************************
 * Copyright (C) 2025 Kamersoft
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
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Provides an endpoint filter that transforms asynchronous paged enumerable results into typed paged response objects.
/// </summary>
/// <typeparam name="TResult">The item type produced by the paged enumerable returned by the endpoint.</typeparam>
public sealed class AsyncPagedEndpointFilter<TResult> : IEndpointFilter
{
	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(
		EndpointFilterInvocationContext context,
		EndpointFilterDelegate next)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(next);

		object? result = await next(context).ConfigureAwait(false);

		if (result is null)
		{
			return result;
		}

		IAsyncPagedEnumerable<TResult>? paged = result switch
		{
			IAsyncPagedEnumerable<TResult> direct => direct,
			ObjectResult { Value: IAsyncPagedEnumerable<TResult> wrapped } => wrapped,
			_ => null
		};

		if (paged is null)
		{
			return result;
		}

		IJsonSerializerContext jsonSerializerContext = context.HttpContext.RequestServices.GetRequiredService<IJsonSerializerContext>();
		return new AsyncPagedResult<TResult>(paged, jsonSerializerContext);
	}
}
