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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace System.Rests;

/// <summary>
/// Builds the REST response of an HTTP response: the first response composer that can compose it, then the response
/// interceptors, both resolved for each response from the caller's services (<see cref="RestResponseContext.Services"/>,
/// the scope that resolved the <see cref="RestClient"/>). Nothing request-dependent is held by the factory, which is
/// registered as a singleton.
/// </summary>
/// <remarks>An aborted context gives an empty 204 response (a new instance each time). Interceptors can short-circuit the
/// process by marking the context as aborted.</remarks>
/// <param name="logger">An optional logger used to record the short-circuits.</param>
public sealed partial class RestResponseFactory(ILogger<RestResponseFactory>? logger = null) : IRestResponseFactory
{
	private readonly ILogger<RestResponseFactory> _logger = logger ?? NullLogger<RestResponseFactory>.Instance;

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

		if (context.IsAborted)
		{
			return new RestResponse { Result = Result.NoContent(), Version = new Version(1, 1) };
		}

		// Resolved from the caller's services: a composer registered as scoped or transient is never shared.
		IRestResponseComposer composer =
			services.GetServices<IRestResponseComposer>().FirstOrDefault(c => c.CanCompose(context))
			?? throw new RestConfigurationException(
				$"{nameof(CreateResponseAsync)}: No composer found for the provided context.");

		try
		{
			RestResponse response = await composer
				.ComposeAsync(context, cancellationToken)
				.ConfigureAwait(false);

			return await ExecuteResponseInterceptorsAsync(context, services, response, cancellationToken)
				.ConfigureAwait(false);
		}
		catch (Exception exception)
			when (exception is not ArgumentNullException
					  and not OperationCanceledException
					  and not RestConfigurationException)
		{
			throw new InvalidOperationException(
				"The response builder failed to build the response.",
				exception);
		}
	}

	private async ValueTask<RestResponse> ExecuteResponseInterceptorsAsync(
		RestResponseContext context,
		IServiceProvider services,
		RestResponse response,
		CancellationToken cancellationToken)
	{
		RestResponse currentResponse = response;
		// Interceptors are registered as transient and may hold per-caller state: resolved for this
		// response from the caller's services, never captured once in this singleton.
		IRestResponseInterceptor[] interceptors = [.. services.GetServices<IRestResponseInterceptor>().OrderBy(i => i.Order)];

		foreach (IRestResponseInterceptor interceptor in interceptors)
		{
			cancellationToken.ThrowIfCancellationRequested();

			currentResponse = await interceptor
				.InterceptAsync(context, currentResponse, cancellationToken)
				.ConfigureAwait(false);

			if (context.IsAborted)
			{
				LogShortCircuitedResponse(_logger, context.Request.Name, currentResponse.Result.StatusCode);
			}
		}

		return currentResponse;
	}

	[LoggerMessage(EventId = 3, Level = LogLevel.Information, Message = "Request {RequestName} short-circuited with status {StatusCode}")]
	private static partial void LogShortCircuitedResponse(ILogger logger, string requestName, HttpStatusCode statusCode);
}
