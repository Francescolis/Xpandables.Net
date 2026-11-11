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

using System.Runtime.CompilerServices;
using System.Security.Claims;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

/// <summary>Pipeline order: exception, authorization, caching, pre-behaviors, unit of work, handler, posts.</summary>
public sealed class PipelineStageOrderTests
{
	[Fact]
	public async Task PreBehavior_RunsAfterAuthorization_PostBehavior_BeforeTheUnitOfWorkCompletes()
	{
		var log = new StageLog();
		await using ServiceProvider provider = Build(log, authenticated: true);

		IMediator mediator = provider.GetRequiredService<IMediator>();

		string response = await mediator.SendAsync<StagedCommand, string>(new StagedCommand());

		Assert.Equal("handled+post", response);
		Assert.Equal(["auth", "pre", "uow-begin", "handler", "post", "uow-end"], log.Entries);
	}

	[Fact]
	public async Task PreBehavior_DoesNotRun_ForAnUnauthenticatedCaller()
	{
		var log = new StageLog();
		await using ServiceProvider provider = Build(log, authenticated: false);

		// The authorization failure reaches the exception behavior, which recovers it.
		IMediator mediator = provider.GetRequiredService<IMediator>();

		string response = await mediator.SendAsync<StagedCommand, string>(new StagedCommand());

		Assert.Equal("recovered", response);
		Assert.Equal(["auth"], log.Entries);
	}

	[Fact]
	public async Task PreBehaviorFailure_ReachesTheExceptionBehavior()
	{
		var log = new StageLog { FailPre = true };
		await using ServiceProvider provider = Build(log, authenticated: true);

		IMediator mediator = provider.GetRequiredService<IMediator>();

		string response = await mediator.SendAsync<StagedCommand, string>(new StagedCommand());

		Assert.Equal("recovered", response);
		Assert.DoesNotContain("handler", log.Entries);
	}

	[Fact]
	public async Task StreamPreBehavior_RunsAfterAuthorization()
	{
		var log = new StageLog();
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddSingleton(log);
		services.AddSingleton<IPipelinePrincipalAccessor>(new LoggingPrincipalAccessor(log, authenticated: true));
		services.AddXStreamRequestHandler<StagedStream, int, StagedStreamHandler>();
		services.AddXPipelinePreBehavior<StagedStream, StagedStreamPre>();
		services.AddXStreamAuthorizationBehavior<StagedStream, int>();
		await using ServiceProvider provider = services.BuildServiceProvider();

		IMediator mediator = provider.GetRequiredService<IMediator>();

		await foreach (int item in mediator.CreateStreamAsync<StagedStream, int>(new StagedStream()))
		{
			Assert.Equal(1, item);
		}

		Assert.Equal(["auth", "pre", "handler"], log.Entries);
	}

	[Fact]
	public async Task PagedStreamPreBehavior_RunsAfterAuthorization()
	{
		var log = new StageLog();
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddSingleton(log);
		services.AddSingleton<IPipelinePrincipalAccessor>(new LoggingPrincipalAccessor(log, authenticated: true));
		services.AddXStreamPagedRequestHandler<StagedPaged, int, StagedPagedHandler>();
		services.AddXPipelinePreBehavior<StagedPaged, StagedPagedPre>();
		services.AddXStreamPagedAuthorizationBehavior<StagedPaged, int>();
		await using ServiceProvider provider = services.BuildServiceProvider();

		IMediator mediator = provider.GetRequiredService<IMediator>();

		await foreach (int item in mediator.CreateStreamPagedAsync<StagedPaged, int>(new StagedPaged()))
		{
			Assert.Equal(1, item);
		}

		Assert.Equal(["auth", "pre", "handler"], log.Entries);
	}

	[Fact]
	public async Task OuterBehaviorRetry_RunsThePreBehaviorAgain()
	{
		var log = new StageLog();
		await using ServiceProvider provider = BuildRetry<RetryOuter>(log);

		IMediator mediator = provider.GetRequiredService<IMediator>();

		string response = await mediator.SendAsync<RetriedCommand, string>(new RetriedCommand());

		Assert.Equal("handled+post|handled+post", response);
		Assert.Equal(["pre", "handler", "post", "pre", "handler", "post"], log.Entries);
	}

	[Fact]
	public async Task InnerBehaviorRetry_RunsThePreBehaviorOnce()
	{
		var log = new StageLog();
		await using ServiceProvider provider = BuildRetry<RetryInner>(log);

		IMediator mediator = provider.GetRequiredService<IMediator>();

		string response = await mediator.SendAsync<RetriedCommand, string>(new RetriedCommand());

		Assert.Equal("handled+post|handled+post", response);
		Assert.Equal(["pre", "handler", "post", "handler", "post"], log.Entries);
	}

	[Fact]
	public void PreBehaviorsOrder_IsBetweenCachingAndTheUnitOfWork() =>
		Assert.Equal(35, HandlerOptions.Default.PreBehaviorsOrder);

	// RetryOuter is ordered below the pre-behaviors by the options; RetryInner has no order and runs after them.
	private static ServiceProvider BuildRetry<TRetry>(StageLog log)
		where TRetry : class, IPipelineBehavior<RetriedCommand, string>
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddSingleton(log);
		services.AddSingleton(new HandlerOptions
		{
			BehaviorOrders = [new() { PipelineName = nameof(RetryOuter), Order = 1 }]
		});
		services.AddXRequestHandler<RetriedCommand, string, RetriedHandler>();
		services.AddXPipelinePreBehavior<RetriedCommand, RetriedPre>();
		services.AddXPipelinePostBehavior<RetriedCommand, string, RetriedPost>();
		services.AddXPipelineBehavior<RetriedCommand, string, TRetry>();
		return services.BuildServiceProvider();
	}

	private static ServiceProvider Build(StageLog log, bool authenticated)
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddSingleton(log);
		services.AddSingleton<IPipelinePrincipalAccessor>(new LoggingPrincipalAccessor(log, authenticated));
		services.AddXRequestHandler<StagedCommand, string, StagedCommandHandler>();
		// Registered innermost first on purpose: the default options order them.
		services.AddXPipelineBehavior<StagedCommand, string, DataUnitOfWorkBehavior>();
		services.AddXPipelinePreBehavior<StagedCommand, StagedPre>();
		services.AddXPipelinePostBehavior<StagedCommand, string, StagedPost>();
		services.AddXAuthorizationBehavior<StagedCommand, string>();
		services.AddXRequestHandlerException<StagedCommand, string, StagedRecovery>();
		services.AddXExceptionBehavior<StagedCommand, string>();
		return services.BuildServiceProvider();
	}
}

public sealed class StageLog
{
	private readonly List<string> _entries = [];

	public bool FailPre { get; init; }

	public IReadOnlyList<string> Entries
	{
		get
		{
			lock (_entries)
			{
				return [.. _entries];
			}
		}
	}

	public void Add(string entry)
	{
		lock (_entries)
		{
			_entries.Add(entry);
		}
	}
}

public sealed class LoggingPrincipalAccessor(StageLog log, bool authenticated) : IPipelinePrincipalAccessor
{
	public ClaimsPrincipal? Principal
	{
		get
		{
			log.Add("auth");
			return authenticated ? new ClaimsPrincipal(new ClaimsIdentity("test"))
				: new ClaimsPrincipal(new ClaimsIdentity());
		}
	}
}

public sealed record StagedCommand : IRequest<string>, IAuthorizedRequest;

public sealed class StagedCommandHandler(StageLog log) : IRequestHandler<StagedCommand, string>
{
	public ValueTask<string> HandleAsync(StagedCommand request, CancellationToken cancellationToken = default)
	{
		log.Add("handler");
		return ValueTask.FromResult("handled");
	}
}

/// <summary>Named as the Xpandables.AspNetCore.Net behavior, so the default options give it order 40.</summary>
public sealed class DataUnitOfWorkBehavior(StageLog log) : IPipelineBehavior<StagedCommand, string>
{
	public async ValueTask<string> HandleAsync(
		StagedCommand request,
		RequestHandler<string> nextHandler,
		CancellationToken cancellationToken = default)
	{
		log.Add("uow-begin");
		string response = await nextHandler();
		log.Add("uow-end");
		return response;
	}
}

public sealed class StagedPre(StageLog log) : IPipelinePreBehavior<StagedCommand>
{
	public ValueTask HandleAsync(StagedCommand request, CancellationToken cancellationToken = default)
	{
		log.Add("pre");
		return log.FailPre ? throw new InvalidOperationException("pre failed") : ValueTask.CompletedTask;
	}
}

public sealed class StagedPost(StageLog log) : IPipelinePostBehavior<StagedCommand, string>
{
	public ValueTask<string> HandleAsync(
		StagedCommand request, string response,
		CancellationToken cancellationToken = default)
	{
		log.Add("post");
		return ValueTask.FromResult(response + "+post");
	}
}

public sealed class StagedRecovery : IRequestHandlerException<StagedCommand, string>
{
	public ValueTask<string> HandleAsync(
		StagedCommand request,
		Exception exception,
		CancellationToken cancellationToken = default) =>
		ValueTask.FromResult("recovered");
}

public sealed record StagedStream : IStreamRequest<int>, IAuthorizedRequest;

public sealed class StagedStreamHandler(StageLog log) : IStreamRequestHandler<StagedStream, int>
{
	public async IAsyncEnumerable<int> HandleAsync(
		StagedStream request,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		log.Add("handler");
		await Task.Yield();
		yield return 1;
	}
}

public sealed class StagedStreamPre(StageLog log) : IPipelinePreBehavior<StagedStream>
{
	public ValueTask HandleAsync(StagedStream request, CancellationToken cancellationToken = default)
	{
		log.Add("pre");
		return ValueTask.CompletedTask;
	}
}

public sealed record StagedPaged : IStreamPagedRequest<int>, IAuthorizedRequest;

public sealed class StagedPagedHandler(StageLog log) : IStreamPagedRequestHandler<StagedPaged, int>
{
	public IAsyncPagedEnumerable<int> HandleAsync(StagedPaged request, CancellationToken cancellationToken = default)
	{
		log.Add("handler");
		return AsyncPagedEnumerable.Create(One(), _ => ValueTask.FromResult(Pagination.FromTotalCount(1)));
	}

	private static async IAsyncEnumerable<int> One()
	{
		await Task.Yield();
		yield return 1;
	}
}

public sealed class StagedPagedPre(StageLog log) : IPipelinePreBehavior<StagedPaged>
{
	public ValueTask HandleAsync(StagedPaged request, CancellationToken cancellationToken = default)
	{
		log.Add("pre");
		return ValueTask.CompletedTask;
	}
}

public sealed record RetriedCommand : IRequest<string>;

public sealed class RetriedHandler(StageLog log) : IRequestHandler<RetriedCommand, string>
{
	public ValueTask<string> HandleAsync(RetriedCommand request, CancellationToken cancellationToken = default)
	{
		log.Add("handler");
		return ValueTask.FromResult("handled");
	}
}

public sealed class RetriedPre(StageLog log) : IPipelinePreBehavior<RetriedCommand>
{
	public ValueTask HandleAsync(RetriedCommand request, CancellationToken cancellationToken = default)
	{
		log.Add("pre");
		return ValueTask.CompletedTask;
	}
}

public sealed class RetriedPost(StageLog log) : IPipelinePostBehavior<RetriedCommand, string>
{
	public ValueTask<string> HandleAsync(
		RetriedCommand request, string response,
		CancellationToken cancellationToken = default)
	{
		log.Add("post");
		return ValueTask.FromResult(response + "+post");
	}
}

/// <summary>Calls the rest of the chain twice; the options order it below the pre-behaviors.</summary>
public sealed class RetryOuter : IPipelineBehavior<RetriedCommand, string>
{
	public async ValueTask<string> HandleAsync(
		RetriedCommand request,
		RequestHandler<string> nextHandler,
		CancellationToken cancellationToken = default) =>
		$"{await nextHandler()}|{await nextHandler()}";
}

/// <summary>Calls the rest of the chain twice; it has no order, so it runs after the pre-behaviors.</summary>
public sealed class RetryInner : IPipelineBehavior<RetriedCommand, string>
{
	public async ValueTask<string> HandleAsync(
		RetriedCommand request,
		RequestHandler<string> nextHandler,
		CancellationToken cancellationToken = default) =>
		$"{await nextHandler()}|{await nextHandler()}";
}
