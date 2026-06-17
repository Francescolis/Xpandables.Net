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

using System.Diagnostics.CodeAnalysis;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers;

/// <summary>
/// Defines a contract for sending requests to handlers and receiving execution results asynchronously.
/// </summary>
/// <remarks>Implementations of this interface coordinate the dispatch of request objects to their corresponding
/// handlers. This abstraction enables decoupling between request senders and handlers, supporting patterns such as CQRS
/// and request/response messaging.
/// <para>Ensure that <c>PipelineExceptionDecorator</c> is registered in the pipeline to handle
/// unhandled exceptions. Without it, exceptions will propagate to the caller.</para></remarks>
public interface IMediator
{
	/// <summary>
	/// Sends a request asynchronously and returns the response.
	/// </summary>
	/// <typeparam name="TRequest">The type of the request.</typeparam>
	/// <typeparam name="TResponse">The type of the response.</typeparam>
	/// <param name="request">The request to send.</param>
	/// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
	/// <returns>A task that represents the asynchronous operation. The task result contains the response.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the <paramref name="request"/> is null.</exception>
	ValueTask<TResponse> SendAsync<TRequest, TResponse>(
		TRequest request,
		CancellationToken cancellationToken = default)
		where TRequest : class, IRequest<TResponse>;

	/// <summary>
	/// Sends the specified request asynchronously and returns the response of its execution.
	/// </summary>
	/// <typeparam name="TResponse">The type of the response produced by the request.</typeparam>
	/// <param name="request">The request object to be sent. Cannot be null.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>A task that represents the asynchronous send operation. The task result contains the execution outcome of the
	/// request.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the <paramref name="request"/> is null.</exception>
	/// <remarks>To handle exceptions, ensure that <c>PipelineExceptionDecorator</c> is registered in the pipeline, 
	/// and an appropriate <c>IPipelineExceptionHandler</c> is implemented. If not registered, 
	/// exceptions that are not handled by the request handler will propagate to the caller.</remarks>
	[RequiresDynamicCode("This method uses dynamic code generation which may not be supported in all environments.")]
	ValueTask<TResponse> SendAsync<TResponse>(
		IRequest<TResponse> request,
		CancellationToken cancellationToken = default);
}

internal static class RequestPipelineCache<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>
{
	public static readonly Func<IServiceProvider, TRequest, CancellationToken, ValueTask<TResponse>> Handler
		= Build();

	private static Func<IServiceProvider, TRequest, CancellationToken, ValueTask<TResponse>> Build()
	{
		return static async (provider, request, ct) =>
		{
			ArgumentNullException.ThrowIfNull(provider);
			ArgumentNullException.ThrowIfNull(request);

			var handler = provider.GetRequiredService<IRequestHandler<TRequest, TResponse>>();

			var behaviorsEnumerable = provider.GetServices<IPipelineBehavior<TRequest, TResponse>>();

			IPipelineBehavior<TRequest, TResponse>[] behaviors =
				behaviorsEnumerable as IPipelineBehavior<TRequest, TResponse>[]
				?? behaviorsEnumerable.ToArray();

			RequestHandler<TResponse> pipeline =
				() => handler.HandleAsync(request, ct);

			// Reverse sans allocations LINQ
			for (int i = behaviors.Length - 1; i >= 0; i--)
			{
				var behavior = behaviors[i];
				var next = pipeline;

				pipeline = () => behavior.HandleAsync(request, next, ct);
			}

			return await pipeline().ConfigureAwait(false);
		};
	}
}
