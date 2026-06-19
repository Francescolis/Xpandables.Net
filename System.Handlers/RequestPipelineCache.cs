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

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers;

internal static class RequestPipelineCache<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>
{
	public static readonly Func<IServiceProvider, TRequest, CancellationToken, ValueTask<TResponse>> HandlerAsync = Build();

	private static Func<IServiceProvider, TRequest, CancellationToken, ValueTask<TResponse>> Build()
	{
		return static async (provider, request, ct) =>
		{
			ArgumentNullException.ThrowIfNull(provider);
			ArgumentNullException.ThrowIfNull(request);

			// ✅ Handler
			IRequestHandler<TRequest, TResponse> handler =
				provider.GetRequiredService<IRequestHandler<TRequest, TResponse>>();

			// ✅ Resolve once
			IPipelineBehavior<TRequest, TResponse>[] behaviors =
				provider.GetServices<IPipelineBehavior<TRequest, TResponse>>() as IPipelineBehavior<TRequest, TResponse>[]
				?? [.. provider.GetServices<IPipelineBehavior<TRequest, TResponse>>()];

			IPipelinePreBehavior<TRequest, TResponse>[] preHandlers =
				provider.GetServices<IPipelinePreBehavior<TRequest, TResponse>>() as IPipelinePreBehavior<TRequest, TResponse>[]
				?? [.. provider.GetServices<IPipelinePreBehavior<TRequest, TResponse>>()];

			IPipelinePostBehavior<TRequest, TResponse>[] postHandlers =
				provider.GetServices<IPipelinePostBehavior<TRequest, TResponse>>() as IPipelinePostBehavior<TRequest, TResponse>[]
				?? [.. provider.GetServices<IPipelinePostBehavior<TRequest, TResponse>>()];

			// ============================
			// ✅ 1. PRE BEHAVIORS
			// ============================
			for (int i = 0; i < preHandlers.Length; i++)
			{
				await preHandlers[i].HandleAsync(request, ct).ConfigureAwait(false);
			}

			// ============================
			// ✅ 2. MAIN PIPELINE
			// ============================

			RequestHandler<TResponse> pipeline =
				() => handler.HandleAsync(request, ct);

			// Reverse sans LINQ
			for (int i = behaviors.Length - 1; i >= 0; i--)
			{
				IPipelineBehavior<TRequest, TResponse> behavior = behaviors[i];
				RequestHandler<TResponse> next = pipeline;

				pipeline = () => behavior.HandleAsync(request, next, ct);
			}

			TResponse? response = await pipeline().ConfigureAwait(false);

			// ============================
			// ✅ 3. POST BEHAVIORS
			// ============================
			for (int i = 0; i < postHandlers.Length; i++)
			{
				response = await postHandlers[i]
					.HandleAsync(request, response, ct)
					.ConfigureAwait(false);
			}

			return response;
		};
	}
}
