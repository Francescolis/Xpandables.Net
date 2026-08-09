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

/// <summary>
/// Dispatches a request with no response through its pre-behaviors, behavior chain and
/// post-behaviors to <see cref="IRequestHandler{TRequest}"/>.
/// </summary>
/// <remarks>
/// This type is public because the source generator emits calls to it into the consuming
/// assembly. It is not part of the surface an application is expected to call directly —
/// use <see cref="IMediator"/>.
/// </remarks>
/// <typeparam name="TRequest">The concrete request type.</typeparam>
public static class RequestPipelineCache<TRequest>
    where TRequest : class, IRequest
{
    /// <summary>
    /// Resolves the handler and behaviors for <typeparamref name="TRequest"/> from the provider
    /// and runs them in configured order.
    /// </summary>
    public static readonly Func<IServiceProvider, TRequest, CancellationToken, ValueTask> HandlerAsync = Build();

    private static Func<IServiceProvider, TRequest, CancellationToken, ValueTask> Build()
    {
        return static async (provider, request, ct) =>
        {
            IRequestHandler<TRequest> handler =
                provider.GetRequiredService<IRequestHandler<TRequest>>();

            IPipelineBehavior<TRequest>[] behaviors =
                provider.GetServices<IPipelineBehavior<TRequest>>() as IPipelineBehavior<TRequest>[]
                    ?? [.. provider.GetServices<IPipelineBehavior<TRequest>>()];

            IPipelinePreBehavior<TRequest>[] pre =
                provider.GetServices<IPipelinePreBehavior<TRequest>>() as IPipelinePreBehavior<TRequest>[]
                    ?? [.. provider.GetServices<IPipelinePreBehavior<TRequest>>()];

            IPipelinePostBehavior<TRequest>[] post =
                provider.GetServices<IPipelinePostBehavior<TRequest>>() as IPipelinePostBehavior<TRequest>[]
                  ?? [.. provider.GetServices<IPipelinePostBehavior<TRequest>>()];

            // Nothing can be reordered unless some kind has two or more behaviors, so the
            // options lookup is skipped entirely for the common pipeline.
            if (behaviors.Length > 1 || pre.Length > 1 || post.Length > 1)
            {
                HandlerOptions options = provider.GetService<HandlerOptions>() ?? HandlerOptions.Default;

                PipelineOrdering.Sort(pre, options.PreBehaviorOrders);
                PipelineOrdering.Sort(behaviors, options.BehaviorOrders);
                PipelineOrdering.Sort(post, options.PostBehaviorOrders);
            }

            for (int i = 0; i < pre.Length; i++)
            {
                await pre[i].HandleAsync(request, ct).ConfigureAwait(false);
            }

            // Building the chain captures the handler, request and token in a closure per link.
            // With no behaviors there is no chain, and the call goes straight to the handler —
            // the closure lives in InvokeChain so that this path allocates none of it.
            if (behaviors.Length == 0)
            {
                await handler.HandleAsync(request, ct).ConfigureAwait(false);
            }
            else
            {
                await InvokeChain(handler, behaviors, request, ct).ConfigureAwait(false);
            }

            for (int i = 0; i < post.Length; i++)
            {
                await post[i].HandleAsync(request, ct).ConfigureAwait(false);
            }
        };
    }

    private static ValueTask InvokeChain(
        IRequestHandler<TRequest> handler,
        IPipelineBehavior<TRequest>[] behaviors,
        TRequest request,
        CancellationToken ct)
    {
        RequestHandler pipeline = () => handler.HandleAsync(request, ct);

        for (int i = behaviors.Length - 1; i >= 0; i--)
        {
            IPipelineBehavior<TRequest> behavior = behaviors[i];
            RequestHandler next = pipeline;
            pipeline = () => behavior.HandleAsync(request, next, ct);
        }

        return pipeline();
    }
}

/// <summary>
/// Dispatches a request through its pre-behaviors, behavior chain and post-behaviors to
/// <see cref="IRequestHandler{TRequest, TResponse}"/> and returns the response.
/// </summary>
/// <remarks>
/// This type is public because the source generator emits calls to it into the consuming
/// assembly. It is not part of the surface an application is expected to call directly —
/// use <see cref="IMediator"/>.
/// </remarks>
/// <typeparam name="TRequest">The concrete request type.</typeparam>
/// <typeparam name="TResponse">The response type.</typeparam>
public static class RequestPipelineCache<TRequest, TResponse>
    where TRequest : class, IRequest<TResponse>
{
    /// <summary>
    /// Resolves the handler and behaviors for <typeparamref name="TRequest"/> from the provider
    /// and runs them in configured order.
    /// </summary>
    public static readonly Func<IServiceProvider, TRequest, CancellationToken, ValueTask<TResponse>> HandlerAsync = Build();

    private static Func<IServiceProvider, TRequest, CancellationToken, ValueTask<TResponse>> Build()
    {
        return static async (provider, request, ct) =>
        {
            IRequestHandler<TRequest, TResponse> handler =
                provider.GetRequiredService<IRequestHandler<TRequest, TResponse>>();

            IPipelineBehavior<TRequest, TResponse>[] behaviors =
                provider.GetServices<IPipelineBehavior<TRequest, TResponse>>() as IPipelineBehavior<TRequest, TResponse>[]
                    ?? [.. provider.GetServices<IPipelineBehavior<TRequest, TResponse>>()];

            IPipelinePreBehavior<TRequest>[] pre =
                provider.GetServices<IPipelinePreBehavior<TRequest>>() as IPipelinePreBehavior<TRequest>[]
                    ?? [.. provider.GetServices<IPipelinePreBehavior<TRequest>>()];

            IPipelinePostBehavior<TRequest, TResponse>[] post =
                provider.GetServices<IPipelinePostBehavior<TRequest, TResponse>>() as IPipelinePostBehavior<TRequest, TResponse>[]
                  ?? [.. provider.GetServices<IPipelinePostBehavior<TRequest, TResponse>>()];

            // Nothing can be reordered unless some kind has two or more behaviors, so the
            // options lookup is skipped entirely for the common pipeline.
            if (behaviors.Length > 1 || pre.Length > 1 || post.Length > 1)
            {
                HandlerOptions options = provider.GetService<HandlerOptions>() ?? HandlerOptions.Default;

                PipelineOrdering.Sort(pre, options.PreBehaviorOrders);
                PipelineOrdering.Sort(behaviors, options.BehaviorOrders);
                PipelineOrdering.Sort(post, options.PostBehaviorOrders);
            }

            for (int i = 0; i < pre.Length; i++)
            {
                await pre[i].HandleAsync(request, ct).ConfigureAwait(false);
            }

            // Building the chain captures the handler, request and token in a closure per link.
            // With no behaviors there is no chain, and the call goes straight to the handler —
            // the closure lives in InvokeChain so that this path allocates none of it.
            TResponse? response = behaviors.Length == 0
                ? await handler.HandleAsync(request, ct).ConfigureAwait(false)
                : await InvokeChain(handler, behaviors, request, ct).ConfigureAwait(false);

            for (int i = 0; i < post.Length; i++)
            {
                response = await post[i].HandleAsync(request, response, ct).ConfigureAwait(false);
            }

            return response;
        };
    }

    private static ValueTask<TResponse> InvokeChain(
        IRequestHandler<TRequest, TResponse> handler,
        IPipelineBehavior<TRequest, TResponse>[] behaviors,
        TRequest request,
        CancellationToken ct)
    {
        RequestHandler<TResponse> pipeline = () => handler.HandleAsync(request, ct);

        for (int i = behaviors.Length - 1; i >= 0; i--)
        {
            IPipelineBehavior<TRequest, TResponse> behavior = behaviors[i];
            RequestHandler<TResponse> next = pipeline;
            pipeline = () => behavior.HandleAsync(request, next, ct);
        }

        return pipeline();
    }
}
