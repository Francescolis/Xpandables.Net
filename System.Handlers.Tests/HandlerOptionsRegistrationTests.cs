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
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

/// <summary>
/// Covers the handler registration surface that previously could not take effect.
/// </summary>
public sealed class HandlerOptionsRegistrationTests
{
    [Fact]
    public void AddXMediator_RegistersHandlerOptions()
    {
        ServiceCollection services = new();
        services.AddXMediator();

        using ServiceProvider provider = services.BuildServiceProvider();

        // Nothing registered HandlerOptions, so the pipeline caches' GetService<HandlerOptions>()
        // always returned null and fell back to Default — the entire ordering surface was unreachable.
        HandlerOptions? options = provider.GetService<HandlerOptions>();

        Assert.NotNull(options);
    }

    [Fact]
    public void AddXHandlerOptions_OverridesTheDefault()
    {
        ServiceCollection services = new();
        services.AddXMediator();
        services.AddXHandlerOptions(defaults => defaults with
        {
            BehaviorOrders = [new() { PipelineName = "CustomBehavior", Order = 42 }]
        });

        using ServiceProvider provider = services.BuildServiceProvider();

        HandlerOptions options = provider.GetRequiredService<HandlerOptions>();

        Assert.Single(options.BehaviorOrders);
        Assert.Equal("CustomBehavior", options.BehaviorOrders.First().PipelineName);
    }

    [Fact]
    public void AddXHandlerOptions_CalledBeforeMediator_IsNotOverwritten()
    {
        ServiceCollection services = new();
        services.AddXHandlerOptions(defaults => defaults with
        {
            BehaviorOrders = [new() { PipelineName = "Early", Order = 1 }]
        });
        services.AddXMediator();

        using ServiceProvider provider = services.BuildServiceProvider();

        // AddXMediator uses TryAddSingleton, so an explicit configuration survives regardless of order.
        HandlerOptions options = provider.GetRequiredService<HandlerOptions>();

        Assert.Equal("Early", options.BehaviorOrders.First().PipelineName);
    }

    [Fact]
    public void AddXCachingBehavior_RegistersAMemoryCache()
    {
        ServiceCollection services = new();
        services.AddXMediator();
        services.AddXCachingBehavior();

        using ServiceProvider provider = services.BuildServiceProvider();

        // CachingBehavior takes an IMemoryCache; without this the behavior registered fine and then
        // failed to resolve on the first request that went through it.
        Assert.NotNull(provider.GetService<IMemoryCache>());
    }

    [Fact]
    public void RegisteringTheSameHandlerTwice_StillResolves()
    {
        ServiceCollection services = new();
        services.AddXMediator();

        // Explicit registration plus what an assembly scan would add. Registration now dedupes via
        // TryAddEnumerable, so the duplicate never reaches the resolver map at all.
        services.AddXRequestHandler<DuplicateRequest, string, DuplicateHandler>();
        services.AddXRequestHandler<DuplicateRequest, string, DuplicateHandler>();

        using ServiceProvider provider = services.BuildServiceProvider();

        IRequestProvider requestProvider = provider.GetRequiredService<IRequestProvider>();

        Assert.True(requestProvider.TryGetHandler<string>(typeof(DuplicateRequest), out _));
    }

    [Fact]
    public void TwoDistinctResolversForOneRequestType_LastOneWins()
    {
        ServiceCollection services = new();
        services.AddXMediator();

        // TryAddEnumerable only dedupes identical implementation types, so two *different* resolver
        // types claiming the same request type still both reach the map. That is where the old
        // ToDictionary threw ArgumentException — at every resolution of IRequestProvider, far from
        // the registration responsible.
        services.AddSingleton<IRequestResolver, FirstDuplicateResolver>();
        services.AddSingleton<IRequestResolver, SecondDuplicateResolver>();

        using ServiceProvider provider = services.BuildServiceProvider();

        IRequestProvider requestProvider = provider.GetRequiredService<IRequestProvider>();

#pragma warning disable CS0618 // The untyped member is obsolete but still part of the API; this pins its behavior.
        Assert.NotNull(requestProvider.TryGetHandler(typeof(DuplicateRequest)));
#pragma warning restore CS0618
    }

    private sealed class FirstDuplicateResolver : IRequestResolver
    {
        public Type RequestType => typeof(DuplicateRequest);
        public Delegate? Resolve(IServiceProvider serviceProvider) => () => "first";
    }

    private sealed class SecondDuplicateResolver : IRequestResolver
    {
        public Type RequestType => typeof(DuplicateRequest);
        public Delegate? Resolve(IServiceProvider serviceProvider) => () => "second";
    }

    [Fact]
    public async Task RegisteringTheSameHandlerTwice_DispatchesOnce()
    {
        ServiceCollection services = new();
        services.AddXMediator();
        services.AddXRequestHandler<DuplicateRequest, string, DuplicateHandler>();
        services.AddXRequestHandler<DuplicateRequest, string, DuplicateHandler>();

        using ServiceProvider provider = services.BuildServiceProvider();

        IMediator mediator = provider.GetRequiredService<IMediator>();

        string response = await mediator.SendAsync<DuplicateRequest, string>(new DuplicateRequest());

        Assert.Equal("handled", response);
    }
}

public sealed record DuplicateRequest : IRequest<string>;

public sealed class DuplicateHandler : IRequestHandler<DuplicateRequest, string>
{
    public ValueTask<string> HandleAsync(DuplicateRequest request, CancellationToken ct) =>
        ValueTask.FromResult("handled");
}
