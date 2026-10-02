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

using System.Net;
using System.Results;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests;

/// <summary>
/// Builds the REST response of an HTTP response: the first response composer that can compose it, then the response
/// interceptors, both resolved for each response from the caller's services (<see cref="RestResponseContext.Services"/>,
/// the scope that resolved the <see cref="RestClient"/>). Nothing request-dependent is held by the factory, which is
/// registered as a singleton.
/// </summary>
/// <remarks>Response interceptors run in ascending <see cref="IRestResponseInterceptor.Order"/> (registration order among
/// equals); each receives the response the previous one returned.</remarks>
public sealed class RestResponseFactory : IRestResponseFactory
{
	/// <inheritdoc />
	public async ValueTask<RestResponse> CreateResponseAsync(
		RestResponseContext context,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(context);
		IServiceProvider services = context.Services
			?? throw new ArgumentException(
				$"The context carries no {nameof(RestResponseContext.Services)}: composers and interceptors are resolved from the " +
				"caller's services, which RestClient sets.", nameof(context));

		// Resolved from the caller's services: a composer registered as scoped or transient is never shared. The first
		// one that can compose the response does.
		IRestResponseComposer? composer = null;
		foreach (IRestResponseComposer candidate in RestOrdering.Resolve<IRestResponseComposer>(services))
		{
			if (candidate.CanCompose(context))
			{
				composer = candidate;
				break;
			}
		}

		if (composer is null)
		{
			throw new RestConfigurationException($"{nameof(CreateResponseAsync)}: No composer found for the provided context.");
		}

		// Interceptors are registered as transient and may hold per-caller state: resolved for this response from the
		// caller's services, never captured once in this singleton. Resolved before composing, so a container failure
		// leaves no composed response behind.
		IRestResponseInterceptor[] interceptors = RestOrdering.ResolveSorted<IRestResponseInterceptor>(
			services, static interceptor => interceptor.Order);

		try
		{
			RestResponse response = await composer
				.ComposeAsync(context, cancellationToken)
				.ConfigureAwait(false);

			return await ExecuteResponseInterceptorsAsync(context, interceptors, response, cancellationToken)
				.ConfigureAwait(false);
		}
		catch (Exception exception)
			when (exception is not ArgumentNullException
					  and not OperationCanceledException
					  and not RestConfigurationException
					  and not HttpRequestException
					  and not IOException)
		{
			throw new InvalidOperationException(
				"The response builder failed to build the response.",
				exception);
		}
	}

	private static async ValueTask<RestResponse> ExecuteResponseInterceptorsAsync(
		RestResponseContext context,
		IRestResponseInterceptor[] interceptors,
		RestResponse response,
		CancellationToken cancellationToken)
	{
		RestResponse currentResponse = response;

		foreach (IRestResponseInterceptor interceptor in interceptors)
		{
			cancellationToken.ThrowIfCancellationRequested();

			currentResponse = await interceptor
				.InterceptAsync(context, currentResponse, cancellationToken)
				.ConfigureAwait(false);
		}

		return currentResponse;
	}
}
