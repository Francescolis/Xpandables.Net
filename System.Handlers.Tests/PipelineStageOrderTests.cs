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

/// <summary>A2: exception → authorization → … → caching → pre-behaviors → unit of work → handler → post-behaviors.</summary>
public sealed class PipelineStageOrderTests
{
	[Fact]
	public async Task PreBehavior_RunsAfterAuthorization_PostBehavior_BeforeTheUnitOfWorkCompletes()
	{
		var log = new StageLog();
		await using ServiceProvider provider = Build(log, authenticated: true);

		string response = await provider.GetRequiredService<IMediator>().SendAsync<StagedCommand, string>(new StagedCommand());

		Assert.Equal("handled+post", response);
		Assert.Equal(["auth", "pre", "uow-begin", "handler", "post", "uow-end"], log.Entries);
	}

	[Fact]
	public async Task PreBehavior_DoesNotRun_ForAnUnauthenticatedCaller()
	{
		var log = new StageLog();
		await using ServiceProvider provider = Build(log, authenticated: false);

		// The authorization failure reaches the exception behavior, which recovers it.
		string response = await provider.GetRequiredService<IMediator>().SendAsync<StagedCommand, string>(new StagedCommand());

		Assert.Equal("recovered", response);
		Assert.Equal(["auth"], log.Entries);
	}

	[Fact]
	public async Task PreBehaviorFailure_ReachesTheExceptionBehavior()
	{
		var log = new StageLog { FailPre = true };
		await using ServiceProvider provider = Build(log, authenticated: true);

		string response = await provider.GetRequiredService<IMediator>().SendAsync<StagedCommand, string>(new StagedCommand());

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

		await foreach (int item in provider.GetRequiredService<IMediator>().CreateStreamAsync<StagedStream, int>(new StagedStream()))
		{
			Assert.Equal(1, item);
		}

		Assert.Equal(["auth", "pre", "handler"], log.Entries);
	}

	[Fact]
	public void PreBehaviorsOrder_IsBetweenCachingAndTheUnitOfWork() =>
		Assert.Equal(35, HandlerOptions.Default.PreBehaviorsOrder);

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
			return authenticated ? new ClaimsPrincipal(new ClaimsIdentity("test")) : new ClaimsPrincipal(new ClaimsIdentity());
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
	public async ValueTask<string> HandleAsync(StagedCommand request, RequestHandler<string> nextHandler, CancellationToken cancellationToken = default)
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
	public ValueTask<string> HandleAsync(StagedCommand request, string response, CancellationToken cancellationToken = default)
	{
		log.Add("post");
		return ValueTask.FromResult(response + "+post");
	}
}

public sealed class StagedRecovery : IRequestHandlerException<StagedCommand, string>
{
	public ValueTask<string> HandleAsync(StagedCommand request, Exception exception, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult("recovered");
}

public sealed record StagedStream : IStreamRequest<int>, IAuthorizedRequest;

public sealed class StagedStreamHandler(StageLog log) : IStreamRequestHandler<StagedStream, int>
{
	public async IAsyncEnumerable<int> HandleAsync(StagedStream request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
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
