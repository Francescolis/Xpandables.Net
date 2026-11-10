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
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Provides an endpoint filter that transforms asynchronous paged enumerable results into typed paged response objects.
/// </summary>
/// <remarks>A <see cref="CursorTokenException"/> or a <see cref="PageSizeOutOfRangeException"/> thrown by the endpoint is
/// answered 400 with problem details.</remarks>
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

		object? result;
		try
		{
			result = await next(context).ConfigureAwait(false);
		}
		catch (CursorTokenException exception)
			when (PaginationProblem.CanAnswer(context.HttpContext))
		{
			// A token or a page size the client sent, refused by Pagination.FromRequest or CursorOptions.ParseToken: a 400.
			return new PaginationProblemResult(exception);
		}
		catch (PageSizeOutOfRangeException exception)
			when (PaginationProblem.CanAnswer(context.HttpContext))
		{
			return new PaginationProblemResult(exception);
		}

		if (result is not IAsyncPagedEnumerable<TResult> paged)
		{
			return result;
		}

		IJsonSerializerContext jsonSerializerContext;
		try
		{
			jsonSerializerContext = context.HttpContext.RequestServices.GetRequiredService<IJsonSerializerContext>();
		}
		catch
		{
			// The sequence will never be streamed: release what it owns (a reader, a response body) before failing.
			await paged.DisposeAsync().ConfigureAwait(false);
			throw;
		}

		return new AsyncPagedResult<TResult>(paged, jsonSerializerContext);
	}
}
