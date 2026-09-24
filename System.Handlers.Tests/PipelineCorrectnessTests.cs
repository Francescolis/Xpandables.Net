using System.Runtime.CompilerServices;
using System.Security.Claims;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

/// <summary>
/// Pipeline defects fixed in 10.1.0: cancellations handed to exception handlers, pre-behaviors
/// skipped for stream and paged requests, the default order ignoring the stream and paged
/// behaviors, and the assembly scanners.
/// </summary>
public sealed class PipelineCorrectnessTests
{
	[Fact]
	public async Task Request_DispatchCancellation_IsNotHandedToTheExceptionHandler()
	{
		ServiceCollection services = new();
		services.AddXMediator();
		services.AddXExceptionBehavior();
		services.AddXRequestHandler<CancellableRequest, string, CancellableRequestHandler>();
		services.AddXRequestHandlerException<CancellableRequest, string, CancellableRequestExceptionHandler>();
		using ServiceProvider provider = services.BuildServiceProvider();
		using CancellationTokenSource cts = new();
		cts.Cancel();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
			await provider.GetRequiredService<IMediator>()
				.SendAsync<CancellableRequest, string>(new CancellableRequest(), cts.Token));
	}

	[Fact]
	public async Task VoidRequest_DispatchCancellation_IsNotHandedToTheExceptionHandler()
	{
		ServiceCollection services = new();
		services.AddXMediator();
		services.AddXExceptionBehavior();
		services.AddXRequestHandler<CancellableVoidRequest, CancellableVoidRequestHandler>();
		services.AddXRequestHandlerException<CancellableVoidRequest, CancellableVoidRequestExceptionHandler>();
		using ServiceProvider provider = services.BuildServiceProvider();
		using CancellationTokenSource cts = new();
		cts.Cancel();
		CancellableVoidRequestExceptionHandler.Called = false;

		await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
			await provider.GetRequiredService<IMediator>().SendAsync(new CancellableVoidRequest(), cts.Token));

		Assert.False(CancellableVoidRequestExceptionHandler.Called);
	}

	[Fact]
	public async Task Request_CancellationNotRequestedByTheCaller_IsStillHandled()
	{
		// A timeout inside the handler (an HttpClient timeout, say) is a failure, not the caller's decision.
		ServiceCollection services = new();
		services.AddXMediator();
		services.AddXExceptionBehavior();
		services.AddXRequestHandler<CancellableRequest, string, CancellableRequestHandler>();
		services.AddXRequestHandlerException<CancellableRequest, string, CancellableRequestExceptionHandler>();
		using ServiceProvider provider = services.BuildServiceProvider();

		string result = await provider.GetRequiredService<IMediator>()
			.SendAsync<CancellableRequest, string>(new CancellableRequest(InternalTimeout: true));

		Assert.Equal("recovered", result);
	}

	[Fact]
	public async Task Stream_PreBehaviors_RunBeforeTheHandler()
	{
		PreBehaviorLog.Clear();
		ServiceCollection services = new();
		services.AddXMediator();
		services.AddXStreamRequestHandler<LoggedStreamRequest, int, LoggedStreamHandler>();
		services.AddXPipelinePreBehavior<LoggedStreamRequest, LoggingPreBehavior<LoggedStreamRequest>>();
		using ServiceProvider provider = services.BuildServiceProvider();

		List<int> items = [];
		await foreach (int item in provider.GetRequiredService<IMediator>()
			.CreateStreamAsync<LoggedStreamRequest, int>(new LoggedStreamRequest()))
		{
			items.Add(item);
		}

		Assert.Equal([1, 2], items);
		Assert.Equal(["PRE", "HANDLER"], PreBehaviorLog.Entries);
	}

	[Fact]
	public async Task Paged_PreBehaviors_RunBeforeTheHandler()
	{
		PreBehaviorLog.Clear();
		ServiceCollection services = new();
		services.AddXMediator();
		services.AddXStreamPagedRequestHandler<LoggedPagedRequest, int, LoggedPagedHandler>();
		services.AddXPipelinePreBehavior<LoggedPagedRequest, LoggingPreBehavior<LoggedPagedRequest>>();
		using ServiceProvider provider = services.BuildServiceProvider();

		IAsyncPagedEnumerable<int> paged = provider.GetRequiredService<IMediator>()
			.CreateStreamPagedAsync<LoggedPagedRequest, int>(new LoggedPagedRequest());

		Pagination pagination = await paged.GetPaginationAsync();
		List<int> items = [];
		await foreach (int item in paged)
		{
			items.Add(item);
		}

		Assert.Equal(2, pagination.TotalCount);
		Assert.Equal([1, 2], items);
		Assert.Equal(["PRE", "HANDLER"], PreBehaviorLog.Entries);
	}

	[Fact]
	public async Task Stream_PreBehaviorFailure_StopsTheRequest()
	{
		PreBehaviorLog.Clear();
		ServiceCollection services = new();
		services.AddXMediator();
		services.AddXStreamRequestHandler<LoggedStreamRequest, int, LoggedStreamHandler>();
		services.AddXPipelinePreBehavior<LoggedStreamRequest, RejectingPreBehavior<LoggedStreamRequest>>();
		using ServiceProvider provider = services.BuildServiceProvider();

		await Assert.ThrowsAsync<InvalidOperationException>(async () =>
		{
			await foreach (int _ in provider.GetRequiredService<IMediator>()
				.CreateStreamAsync<LoggedStreamRequest, int>(new LoggedStreamRequest()))
			{
			}
		});

		Assert.DoesNotContain("HANDLER", PreBehaviorLog.Entries);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task Stream_DefaultOrder_PutsTheExceptionBehaviorOutsideAuthorization(bool authorizationRegisteredFirst)
	{
		ServiceCollection services = new();
		services.AddXMediator();
		RegisterAuthorizationAndException(services, authorizationRegisteredFirst);
		services.AddXStreamRequestHandler<GuardedStreamRequest, int, GuardedStreamHandler>();
		services.AddScoped<IRequestHandlerException<GuardedStreamRequest, int>, GuardedExceptionHandler>();
		services.AddSingleton<IPipelinePrincipalAccessor>(new TestPrincipalAccessor(new ClaimsPrincipal(new ClaimsIdentity())));
		using ServiceProvider provider = services.BuildServiceProvider();

		List<int> items = [];
		await foreach (int item in provider.GetRequiredService<IMediator>()
			.CreateStreamAsync<GuardedStreamRequest, int>(new GuardedStreamRequest()))
		{
			items.Add(item);
		}

		Assert.Equal([GuardedExceptionHandler.RecoveredValue], items);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task Paged_DefaultOrder_PutsTheExceptionBehaviorOutsideAuthorization(bool authorizationRegisteredFirst)
	{
		ServiceCollection services = new();
		services.AddXMediator();
		RegisterAuthorizationAndException(services, authorizationRegisteredFirst);
		services.AddXStreamPagedRequestHandler<GuardedPagedRequest, int, GuardedPagedHandler>();
		services.AddScoped<IRequestHandlerException<GuardedPagedRequest, int>, GuardedExceptionHandler>();
		services.AddSingleton<IPipelinePrincipalAccessor>(new TestPrincipalAccessor(new ClaimsPrincipal(new ClaimsIdentity())));
		using ServiceProvider provider = services.BuildServiceProvider();

		List<int> items = [];
		await foreach (int item in provider.GetRequiredService<IMediator>()
			.CreateStreamPagedAsync<GuardedPagedRequest, int>(new GuardedPagedRequest()))
		{
			items.Add(item);
		}

		Assert.Equal([GuardedExceptionHandler.RecoveredValue], items);
	}

	[Fact]
	public async Task AddXRequestHandlers_RegistersEveryHandlerInterfaceOfAClass()
	{
		ServiceCollection services = new();
		services.AddXMediator();
		services.AddXRequestHandlers(typeof(MultiRequestHandler).Assembly);
		using ServiceProvider provider = services.BuildServiceProvider();
		using IServiceScope scope = provider.CreateScope();

		Assert.IsType<MultiRequestHandler>(scope.ServiceProvider.GetService<IRequestHandler<MultiFirstRequest, string>>());
		Assert.IsType<MultiRequestHandler>(scope.ServiceProvider.GetService<IRequestHandler<MultiSecondRequest, int>>());
		Assert.IsType<MultiRequestHandler>(scope.ServiceProvider.GetService<IRequestHandlerException<MultiFirstRequest, string>>());

		IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
		Assert.Equal("first", await mediator.SendAsync<MultiFirstRequest, string>(new MultiFirstRequest()));
		Assert.Equal(2, await mediator.SendAsync<MultiSecondRequest, int>(new MultiSecondRequest()));
	}

	[Fact]
	public void AddXPipelineBehaviors_RegistersASealedOpenGenericBehaviorAsOpenGeneric()
	{
		ServiceCollection services = new();
		services.AddXMediator();
		services.AddXRequestHandler<MultiFirstRequest, string, MultiRequestHandler>();
		services.AddXPipelineBehaviors(typeof(PipelineCorrectnessTests).Assembly);

		Assert.Contains(services, d =>
			d.ServiceType == typeof(IPipelineBehavior<,>) && d.ImplementationType == typeof(SuffixBehavior<,>));
		Assert.DoesNotContain(services, d =>
			d.ImplementationType == typeof(SuffixBehavior<,>) && d.ServiceType != typeof(IPipelineBehavior<,>));

		using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
		using IServiceScope scope = provider.CreateScope();

		Assert.Contains(
			scope.ServiceProvider.GetServices<IPipelineBehavior<MultiFirstRequest, string>>(),
			b => b is SuffixBehavior<MultiFirstRequest, string>);
	}

	private static void RegisterAuthorizationAndException(IServiceCollection services, bool authorizationFirst)
	{
		if (authorizationFirst)
		{
			services.AddXAuthorizationBehavior();
			services.AddXExceptionBehavior();
		}
		else
		{
			services.AddXExceptionBehavior();
			services.AddXAuthorizationBehavior();
		}
	}
}

public sealed record CancellableRequest(bool InternalTimeout = false) : IRequest<string>;

public sealed class CancellableRequestHandler : IRequestHandler<CancellableRequest, string>
{
	public ValueTask<string> HandleAsync(CancellableRequest request, CancellationToken cancellationToken = default)
	{
		if (request.InternalTimeout)
		{
			throw new TaskCanceledException("The downstream call timed out.");
		}

		cancellationToken.ThrowIfCancellationRequested();
		return ValueTask.FromResult("done");
	}
}

public sealed class CancellableRequestExceptionHandler : IRequestHandlerException<CancellableRequest, string>
{
	public ValueTask<string> HandleAsync(CancellableRequest request, Exception exception, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult("recovered");
}

public sealed record CancellableVoidRequest : IRequest;

public sealed class CancellableVoidRequestHandler : IRequestHandler<CancellableVoidRequest>
{
	public ValueTask HandleAsync(CancellableVoidRequest request, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		return ValueTask.CompletedTask;
	}
}

public sealed class CancellableVoidRequestExceptionHandler : IRequestHandlerException<CancellableVoidRequest>
{
	public static bool Called;

	public ValueTask HandleAsync(CancellableVoidRequest request, Exception exception, CancellationToken cancellationToken = default)
	{
		Called = true;
		return ValueTask.CompletedTask;
	}
}

internal static class PreBehaviorLog
{
	private static readonly List<string> s_entries = [];

	public static IReadOnlyList<string> Entries
	{
		get
		{
			lock (s_entries)
			{
				return [.. s_entries];
			}
		}
	}

	public static void Add(string entry)
	{
		lock (s_entries)
		{
			s_entries.Add(entry);
		}
	}

	public static void Clear()
	{
		lock (s_entries)
		{
			s_entries.Clear();
		}
	}
}

public sealed class LoggingPreBehavior<TRequest> : IPipelinePreBehavior<TRequest>
	where TRequest : class, IRequestBase
{
	public ValueTask HandleAsync(TRequest request, CancellationToken cancellationToken = default)
	{
		PreBehaviorLog.Add("PRE");
		return ValueTask.CompletedTask;
	}
}

public sealed class RejectingPreBehavior<TRequest> : IPipelinePreBehavior<TRequest>
	where TRequest : class, IRequestBase
{
	public ValueTask HandleAsync(TRequest request, CancellationToken cancellationToken = default) =>
		throw new InvalidOperationException("Rejected by the pre-behavior.");
}

public sealed record LoggedStreamRequest : IStreamRequest<int>;

public sealed class LoggedStreamHandler : IStreamRequestHandler<LoggedStreamRequest, int>
{
	public IAsyncEnumerable<int> HandleAsync(LoggedStreamRequest request, CancellationToken cancellationToken = default)
	{
		PreBehaviorLog.Add("HANDLER");
		return new[] { 1, 2 }.ToAsyncEnumerable();
	}
}

public sealed record LoggedPagedRequest : IStreamPagedRequest<int>;

public sealed class LoggedPagedHandler : IStreamPagedRequestHandler<LoggedPagedRequest, int>
{
	public IAsyncPagedEnumerable<int> HandleAsync(LoggedPagedRequest request, CancellationToken cancellationToken = default)
	{
		PreBehaviorLog.Add("HANDLER");
		return AsyncPagedEnumerable.Create(
			new[] { 1, 2 }.ToAsyncEnumerable(),
			_ => ValueTask.FromResult(Pagination.FromTotalCount(2)));
	}
}

public sealed record GuardedStreamRequest : IStreamRequest<int>, IAuthorizedRequest;

public sealed class GuardedStreamHandler : IStreamRequestHandler<GuardedStreamRequest, int>
{
	public IAsyncEnumerable<int> HandleAsync(GuardedStreamRequest request, CancellationToken cancellationToken = default) =>
		new[] { 1 }.ToAsyncEnumerable();
}

public sealed record GuardedPagedRequest : IStreamPagedRequest<int>, IAuthorizedRequest;

public sealed class GuardedPagedHandler : IStreamPagedRequestHandler<GuardedPagedRequest, int>
{
	public IAsyncPagedEnumerable<int> HandleAsync(GuardedPagedRequest request, CancellationToken cancellationToken = default) =>
		AsyncPagedEnumerable.Create(new[] { 1 }.ToAsyncEnumerable(), _ => ValueTask.FromResult(Pagination.FromTotalCount(1)));
}

public sealed class GuardedExceptionHandler :
	IRequestHandlerException<GuardedStreamRequest, int>,
	IRequestHandlerException<GuardedPagedRequest, int>
{
	public const int RecoveredValue = -401;

	public ValueTask<int> HandleAsync(GuardedStreamRequest request, Exception exception, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult(exception is UnauthorizedAccessException ? RecoveredValue : 0);

	public ValueTask<int> HandleAsync(GuardedPagedRequest request, Exception exception, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult(exception is UnauthorizedAccessException ? RecoveredValue : 0);
}

public sealed record MultiFirstRequest : IRequest<string>;

public sealed record MultiSecondRequest : IRequest<int>;

public sealed class MultiRequestHandler :
	IRequestHandler<MultiFirstRequest, string>,
	IRequestHandler<MultiSecondRequest, int>,
	IRequestHandlerException<MultiFirstRequest, string>
{
	public ValueTask<string> HandleAsync(MultiFirstRequest request, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult("first");

	public ValueTask<int> HandleAsync(MultiSecondRequest request, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult(2);

	public ValueTask<string> HandleAsync(MultiFirstRequest request, Exception exception, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult("recovered");
}

public sealed class SuffixBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>
{
	public async ValueTask<TResponse> HandleAsync(
		TRequest request, RequestHandler<TResponse> nextHandler, CancellationToken cancellationToken = default)
	{
		TResponse response = await nextHandler();
		return response is string text ? (TResponse)(object)(text + "+suffix") : response;
	}
}
