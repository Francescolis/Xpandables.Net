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

public static class RequestPipelineCache<TRequest>
    where TRequest : class, IRequest
{
    public static readonly Func<IServiceProvider, TRequest, CancellationToken, ValueTask> HandlerAsync = Build();

    private static Func<IServiceProvider, TRequest, CancellationToken, ValueTask> Build()
    {
        return static async (provider, request, ct) =>
        {
            HandlerOptions options = provider.GetService<HandlerOptions>() ?? HandlerOptions.Default;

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

            Array.Sort(pre, (a, b) =>
                GetOrder(options.PreBehaviorOrders, a.GetType())
                .CompareTo(GetOrder(options.PreBehaviorOrders, b.GetType())));

            Array.Sort(behaviors, (a, b) =>
                GetOrder(options.BehaviorOrders, a.GetType())
                .CompareTo(GetOrder(options.BehaviorOrders, b.GetType())));

            Array.Sort(post, (a, b) =>
                GetOrder(options.PostBehaviorOrders, a.GetType())
                .CompareTo(GetOrder(options.PostBehaviorOrders, b.GetType())));

            for (int i = 0; i < pre.Length; i++)
            {
                await pre[i].HandleAsync(request, ct).ConfigureAwait(false);
            }

            RequestHandler pipeline = () => handler.HandleAsync(request, ct);

            for (int i = behaviors.Length - 1; i >= 0; i--)
            {
                IPipelineBehavior<TRequest> b = behaviors[i];
                RequestHandler next = pipeline;
                pipeline = () => b.HandleAsync(request, next, ct);
            }

            await pipeline().ConfigureAwait(false);

            for (int i = 0; i < post.Length; i++)
            {
                await post[i].HandleAsync(request, ct).ConfigureAwait(false);
            }
        };
    }

    private static int GetOrder(
        IReadOnlyCollection<HandlerOptions.PipelineOrder> orders,
        Type type)
    {
        string name = type.Name.Split('`')[0];

        foreach (HandlerOptions.PipelineOrder o in orders)
        {
            if (o.PipelineName == name)
            {
                return o.Order;
            }
        }

        return int.MaxValue;
    }
}

public static class RequestPipelineCache<TRequest, TResponse>
    where TRequest : class, IRequest<TResponse>
{
    public static readonly Func<IServiceProvider, TRequest, CancellationToken, ValueTask<TResponse>> HandlerAsync = Build();

    private static Func<IServiceProvider, TRequest, CancellationToken, ValueTask<TResponse>> Build()
    {
        return static async (provider, request, ct) =>
        {
            HandlerOptions options = provider.GetService<HandlerOptions>() ?? HandlerOptions.Default;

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

            Array.Sort(pre, (a, b) =>
                GetOrder(options.PreBehaviorOrders, a.GetType())
                .CompareTo(GetOrder(options.PreBehaviorOrders, b.GetType())));

            Array.Sort(behaviors, (a, b) =>
                GetOrder(options.BehaviorOrders, a.GetType())
                .CompareTo(GetOrder(options.BehaviorOrders, b.GetType())));

            Array.Sort(post, (a, b) =>
                GetOrder(options.PostBehaviorOrders, a.GetType())
                .CompareTo(GetOrder(options.PostBehaviorOrders, b.GetType())));

            for (int i = 0; i < pre.Length; i++)
            {
                await pre[i].HandleAsync(request, ct).ConfigureAwait(false);
            }

            RequestHandler<TResponse> pipeline = () => handler.HandleAsync(request, ct);

            for (int i = behaviors.Length - 1; i >= 0; i--)
            {
                IPipelineBehavior<TRequest, TResponse> b = behaviors[i];
                RequestHandler<TResponse> next = pipeline;
                pipeline = () => b.HandleAsync(request, next, ct);
            }

            TResponse? response = await pipeline().ConfigureAwait(false);

            for (int i = 0; i < post.Length; i++)
            {
                response = await post[i].HandleAsync(request, response, ct).ConfigureAwait(false);
            }

            return response;
        };
    }

    private static int GetOrder(
        IReadOnlyCollection<HandlerOptions.PipelineOrder> orders,
        Type type)
    {
        string name = type.Name.Split('`')[0];

        foreach (HandlerOptions.PipelineOrder o in orders)
        {
            if (o.PipelineName == name)
            {
                return o.Order;
            }
        }

        return int.MaxValue;
    }
}
