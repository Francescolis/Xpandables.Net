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

namespace System.Handlers.Tests;

/// <summary>
/// Covers the handler registration surface: handler options, and a handler or resolver registered twice.
/// </summary>
public sealed class HandlerOptionsRegistrationTests
{
    [Fact]
    public void AddXMediator_RegistersHandlerOptions()
    {
        ServiceCollection services = new();
        services.AddXMediator();

        using ServiceProvider provider = services.BuildServiceProvider();

        // AddXMediator registers HandlerOptions, so the pipeline caches find the ordering surface.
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
    public void RegisteringTheSameHandlerTwice_StillResolves()
    {
        ServiceCollection services = new();
        services.AddXMediator();

        // Explicit registration plus what the generated registration adds. Registration dedupes with
        // TryAddEnumerable, so the duplicate never reaches the resolver map.
        services.AddXRequestHandler<DuplicateRequest, string, DuplicateHandler>();
        services.AddXRequestHandler<DuplicateRequest, string, DuplicateHandler>();

        using ServiceProvider provider = services.BuildServiceProvider();

        IRequestProvider requestProvider = provider.GetRequiredService<IRequestProvider>();

        Assert.True(requestProvider.TryGetHandler<string>(typeof(DuplicateRequest), out _));
    }

    [Fact]
    public async Task TwoDistinctResolversForOneRequestType_LastOneWins()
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

        Assert.True(requestProvider.TryGetHandler(typeof(DuplicateRequest), out Func<IServiceProvider, IRequest<string>, CancellationToken, ValueTask<string>>? handler));
        Assert.Equal("second", await handler(provider, new DuplicateRequest(), CancellationToken.None));
    }

    [Theory] // the stream and the paged stream resolver share the request type: neither may hide the other
    [InlineData(true)]
    [InlineData(false)]
    public async Task StreamAndPagedRequestType_KeepsBothHandlers_ForUntypedDispatch(bool pagedFirst)
    {
        ServiceCollection services = new();
        services.AddXMediator();
        if (pagedFirst)
        {
            services.AddXStreamPagedRequestHandler<DualStreamRequest, string, DualPagedHandler>();
            services.AddXStreamRequestHandler<DualStreamRequest, string, DualStreamHandler>();
        }
        else
        {
            services.AddXStreamRequestHandler<DualStreamRequest, string, DualStreamHandler>();
            services.AddXStreamPagedRequestHandler<DualStreamRequest, string, DualPagedHandler>();
        }

        await using ServiceProvider provider = services.BuildServiceProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        List<string> paged = await mediator.CreateStreamPagedAsync<string>((IStreamPagedRequest<string>)new DualStreamRequest()).ToListAsync();
        List<string> stream = await mediator.CreateStreamAsync<string>((IStreamRequest<string>)new DualStreamRequest()).ToListAsync();

        Assert.Equal(["paged"], paged);
        Assert.Equal(["stream"], stream);
    }

    [Fact]
    public async Task ResolverOfAnotherKind_RegisteredLast_DoesNotHideTheHandler()
    {
        ServiceCollection services = new();
        services.AddXMediator();
        services.AddXRequestHandler<DuplicateRequest, string, DuplicateHandler>();
        services.AddSingleton<IRequestResolver, StreamFormDuplicateResolver>();

        await using ServiceProvider provider = services.BuildServiceProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        Assert.Equal("handled", await mediator.SendAsync<string>(new DuplicateRequest()));
    }

    private sealed class StreamFormDuplicateResolver : IRequestResolver
    {
        public Type RequestType => typeof(DuplicateRequest);
        public Delegate? Resolve(IServiceProvider serviceProvider) =>
            new Func<IServiceProvider, IStreamRequest<string>, CancellationToken, IAsyncEnumerable<string>>((_, _, _) => AsyncEnumerable.Empty<string>());
    }

    private sealed class FirstDuplicateResolver : IRequestResolver
    {
        public Type RequestType => typeof(DuplicateRequest);
        public Delegate? Resolve(IServiceProvider serviceProvider) =>
            new Func<IServiceProvider, IRequest<string>, CancellationToken, ValueTask<string>>((_, _, _) => ValueTask.FromResult("first"));
    }

    private sealed class SecondDuplicateResolver : IRequestResolver
    {
        public Type RequestType => typeof(DuplicateRequest);
        public Delegate? Resolve(IServiceProvider serviceProvider) =>
            new Func<IServiceProvider, IRequest<string>, CancellationToken, ValueTask<string>>((_, _, _) => ValueTask.FromResult("second"));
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

public sealed record DualStreamRequest : IStreamRequest<string>, IStreamPagedRequest<string>;

public sealed class DualStreamHandler : IStreamRequestHandler<DualStreamRequest, string>
{
    public async IAsyncEnumerable<string> HandleAsync(DualStreamRequest request, [Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        await Task.Yield();
        yield return "stream";
    }
}

public sealed class DualPagedHandler : IStreamPagedRequestHandler<DualStreamRequest, string>
{
    public IAsyncPagedEnumerable<string> HandleAsync(DualStreamRequest request, CancellationToken ct) =>
        AsyncPagedEnumerable.Create(Items(), _ => ValueTask.FromResult(Pagination.FromTotalCount(1)));

    private static async IAsyncEnumerable<string> Items()
    {
        await Task.Yield();
        yield return "paged";
    }
}
