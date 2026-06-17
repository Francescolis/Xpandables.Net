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

using Microsoft.Extensions.DependencyInjection;

internal static class RequestPipelineCache<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>
{
	/// <summary>
	/// Gets the compiled asynchronous handler function that processes requests of type <typeparamref name="TRequest"/> and
	/// returns responses of type <typeparamref name="TResponse"/>.
	/// </summary>
	public static readonly Func<IServiceProvider, TRequest, CancellationToken, ValueTask<TResponse>> HandlerAsync = Build();

	private static Func<IServiceProvider, TRequest, CancellationToken, ValueTask<TResponse>> Build()
	{
		return static async (provider, request, ct) =>
		{
			ArgumentNullException.ThrowIfNull(provider);
			ArgumentNullException.ThrowIfNull(request);

			IRequestHandler<TRequest, TResponse> handler =
				provider.GetRequiredService<IRequestHandler<TRequest, TResponse>>();

			IEnumerable<IPipelineBehavior<TRequest, TResponse>> behaviorsEnumerable =
				provider.GetServices<IPipelineBehavior<TRequest, TResponse>>();

			IPipelineBehavior<TRequest, TResponse>[] behaviors =
				behaviorsEnumerable as IPipelineBehavior<TRequest, TResponse>[]
				?? behaviorsEnumerable.ToArray();

			RequestHandler<TResponse> pipeline =
				() => handler.HandleAsync(request, ct);

			// Reverse sans allocations LINQ
			for (int i = behaviors.Length - 1; i >= 0; i--)
			{
				IPipelineBehavior<TRequest, TResponse> behavior = behaviors[i];
				RequestHandler<TResponse> next = pipeline;

				pipeline = () => behavior.HandleAsync(request, next, ct);
			}

			return await pipeline().ConfigureAwait(false);
		};
	}
}
