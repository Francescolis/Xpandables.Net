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
		return static (provider, request, ct) =>
		{
			ArgumentNullException.ThrowIfNull(provider);
			ArgumentNullException.ThrowIfNull(request);

			IRequestHandler<TRequest, TResponse> handler =
			provider.GetRequiredService<IRequestHandler<TRequest, TResponse>>();

			IPipelinePreBehavior<TRequest, TResponse>[] pre =
				provider.GetServices<IPipelinePreBehavior<TRequest, TResponse>>() as IPipelinePreBehavior<TRequest, TResponse>[]
					?? [.. provider.GetServices<IPipelinePreBehavior<TRequest, TResponse>>()];

			IPipelineBehavior<TRequest, TResponse>[] behaviors =
				provider.GetServices<IPipelineBehavior<TRequest, TResponse>>() as IPipelineBehavior<TRequest, TResponse>[]
					?? [.. provider.GetServices<IPipelineBehavior<TRequest, TResponse>>()];

			IPipelinePostBehavior<TRequest, TResponse>[] post =
				provider.GetServices<IPipelinePostBehavior<TRequest, TResponse>>() as IPipelinePostBehavior<TRequest, TResponse>[]
					?? [.. provider.GetServices<IPipelinePostBehavior<TRequest, TResponse>>()];

			// =========================
			// ✅ CONSTRUCTION LINÉARISÉE
			// =========================

			return Execute(request, ct);

			async ValueTask<TResponse> Execute(TRequest req, CancellationToken token)
			{
				// PRE
				for (int i = 0; i < pre.Length; i++)
				{
					await pre[i].HandleAsync(req, token).ConfigureAwait(false);
				}

				// PIPELINE FLATTEN
				ValueTask<TResponse> CallHandler() => handler.HandleAsync(req, token);

				ValueTask<TResponse> current = CallHandler();

				for (int i = behaviors.Length - 1; i >= 0; i--)
				{
					IPipelineBehavior<TRequest, TResponse> b = behaviors[i];
					ValueTask<TResponse> next = current;

					current = b.HandleAsync(req, () => next, token);
				}

				TResponse? response = await current.ConfigureAwait(false);

				// POST
				for (int i = 0; i < post.Length; i++)
				{
					response = await post[i]
						.HandleAsync(req, response, token)
						.ConfigureAwait(false);
				}

				return response;
			}
		};
	}
}
