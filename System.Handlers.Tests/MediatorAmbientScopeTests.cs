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
/// Pins the ambient request scope established by the mediator.
/// </summary>
/// <remarks>
/// <para>The dispatch methods used to open the scope with <c>using</c> and then <em>return</em> the pipeline's
/// task or enumerable, disposing the scope before the returned work completed.</para>
/// <para>The awaited shapes survived that by accident: the pipeline's first <c>await</c> captures an
/// <see cref="Threading.ExecutionContext"/> that still carries the ambient value, and restoring the
/// <see cref="Threading.AsyncLocal{T}"/> in the caller afterwards does not reach that captured context. The
/// <em>lazy</em> shapes had no such protection — nothing is captured until enumeration begins, which happens
/// after the scope is long gone — so streaming and paged dispatch genuinely lost the scope.</para>
/// <para>The awaited cases are covered here too, to pin behaviour that previously held only incidentally.</para>
/// </remarks>
public sealed class MediatorAmbientScopeTests
{
    [Fact]
    public async Task SendAsync_Typed_ScopeIsAmbientInsideHandler()
    {
        using ServiceProvider provider = Build(services =>
            services.AddXRequestHandler<ScopeProbeRequest, bool, ScopeProbeHandler>());

        IMediator mediator = provider.GetRequiredService<IMediator>();

        bool sawScope = await mediator.SendAsync<ScopeProbeRequest, bool>(new ScopeProbeRequest());

        Assert.True(sawScope);
    }

    [Fact]
    public async Task SendAsync_Void_ScopeIsAmbientInsideHandler()
    {
        var probe = new ScopeProbe();

        using ServiceProvider provider = Build(services =>
        {
            services.AddSingleton(probe);
            services.AddXRequestHandler<VoidScopeProbeRequest, VoidScopeProbeHandler>();
        });

        IMediator mediator = provider.GetRequiredService<IMediator>();

        await mediator.SendAsync(new VoidScopeProbeRequest());

        Assert.True(probe.SawScope);
    }

    [Fact]
    public async Task SendAsync_Typed_ScopeSurvivesAnAwaitInsideTheHandler()
    {
        using ServiceProvider provider = Build(services =>
            services.AddXRequestHandler<AsyncScopeProbeRequest, bool, AsyncScopeProbeHandler>());

        IMediator mediator = provider.GetRequiredService<IMediator>();

        bool sawScope = await mediator.SendAsync<AsyncScopeProbeRequest, bool>(new AsyncScopeProbeRequest());

        Assert.True(sawScope);
    }

    [Fact]
    public async Task CreateStreamAsync_ScopeIsAmbientDuringEnumeration()
    {
        using ServiceProvider provider = Build(services =>
            services.AddXStreamRequestHandler<StreamScopeProbeRequest, bool, StreamScopeProbeHandler>());

        IMediator mediator = provider.GetRequiredService<IMediator>();

        List<bool> observed = [];

        await foreach (bool sawScope in mediator.CreateStreamAsync<StreamScopeProbeRequest, bool>(
            new StreamScopeProbeRequest()))
        {
            observed.Add(sawScope);
        }

        Assert.NotEmpty(observed);
        Assert.All(observed, Assert.True);
    }

    [Fact]
    public async Task CreateStreamPagedAsync_ScopeIsAmbientDuringEnumeration()
    {
        using ServiceProvider provider = Build(services =>
            services.AddXStreamPagedRequestHandler<PagedScopeProbeRequest, bool, PagedScopeProbeHandler>());

        IMediator mediator = provider.GetRequiredService<IMediator>();

        List<bool> observed = [];

        await foreach (bool sawScope in mediator.CreateStreamPagedAsync<PagedScopeProbeRequest, bool>(
            new PagedScopeProbeRequest()))
        {
            observed.Add(sawScope);
        }

        Assert.NotEmpty(observed);
        Assert.All(observed, Assert.True);
    }

    [Fact]
    public async Task CreateStreamPagedAsync_PaginationStillResolves()
    {
        using ServiceProvider provider = Build(services =>
            services.AddXStreamPagedRequestHandler<PagedScopeProbeRequest, bool, PagedScopeProbeHandler>());

        IMediator mediator = provider.GetRequiredService<IMediator>();

        IAsyncPagedEnumerable<bool> paged = mediator.CreateStreamPagedAsync<PagedScopeProbeRequest, bool>(
            new PagedScopeProbeRequest());

        // Pagination goes through the same deferred path as enumeration, so the scope wrapper must
        // not break it.
        Pagination pagination = await paged.GetPaginationAsync();

        Assert.Equal(3, pagination.TotalCount);
    }

    [Fact]
    public async Task RequestScopeAccessor_IsRestoredAfterDispatch()
    {
        using ServiceProvider provider = Build(services =>
            services.AddXRequestHandler<ScopeProbeRequest, bool, ScopeProbeHandler>());

        IMediator mediator = provider.GetRequiredService<IMediator>();

        Assert.Null(RequestScopeAccessor.Current);

        _ = await mediator.SendAsync<ScopeProbeRequest, bool>(new ScopeProbeRequest());

        Assert.Null(RequestScopeAccessor.Current);
    }

    private static ServiceProvider Build(Action<IServiceCollection> configure)
    {
        ServiceCollection services = new();
        services.AddXMediator();
        configure(services);
        return services.BuildServiceProvider();
    }
}

public sealed class ScopeProbe
{
    public bool SawScope { get; set; }
}

public sealed record ScopeProbeRequest : IRequest<bool>;

public sealed class ScopeProbeHandler : IRequestHandler<ScopeProbeRequest, bool>
{
    public ValueTask<bool> HandleAsync(ScopeProbeRequest request, CancellationToken ct) =>
        ValueTask.FromResult(RequestScopeAccessor.Current is not null);
}

public sealed record AsyncScopeProbeRequest : IRequest<bool>;

public sealed class AsyncScopeProbeHandler : IRequestHandler<AsyncScopeProbeRequest, bool>
{
    public async ValueTask<bool> HandleAsync(AsyncScopeProbeRequest request, CancellationToken ct)
    {
        await Task.Yield();
        return RequestScopeAccessor.Current is not null;
    }
}

public sealed record VoidScopeProbeRequest : IRequest;

public sealed class VoidScopeProbeHandler(ScopeProbe probe) : IRequestHandler<VoidScopeProbeRequest>
{
    public async ValueTask HandleAsync(VoidScopeProbeRequest request, CancellationToken ct)
    {
        await Task.Yield();
        probe.SawScope = RequestScopeAccessor.Current is not null;
    }
}

public sealed record PagedScopeProbeRequest : IStreamPagedRequest<bool>;

public sealed class PagedScopeProbeHandler : IStreamPagedRequestHandler<PagedScopeProbeRequest, bool>
{
    public IAsyncPagedEnumerable<bool> HandleAsync(
        PagedScopeProbeRequest request,
        CancellationToken cancellationToken = default) =>
        AsyncPagedEnumerable.Create(
            Probe(cancellationToken),
            _ => ValueTask.FromResult(Pagination.FromTotalCount(3)));

    private static async IAsyncEnumerable<bool> Probe(
        [Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        for (int i = 0; i < 3; i++)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            yield return RequestScopeAccessor.Current is not null;
        }
    }
}

public sealed record StreamScopeProbeRequest : IStreamRequest<bool>;

public sealed class StreamScopeProbeHandler : IStreamRequestHandler<StreamScopeProbeRequest, bool>
{
    public async IAsyncEnumerable<bool> HandleAsync(
        StreamScopeProbeRequest request,
        [Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        for (int i = 0; i < 3; i++)
        {
            await Task.Yield();
            yield return RequestScopeAccessor.Current is not null;
        }
    }
}
