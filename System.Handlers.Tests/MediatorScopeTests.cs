using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

public sealed class MediatorScopeTests
{
	[Fact]
	public async Task NestedDispatch_InSameScope_AllocatesNothing()
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddXRequestHandler<SyncQuery, int, SyncQueryHandler>();
		await using ServiceProvider root = services.BuildServiceProvider();
		await using AsyncServiceScope scope = root.CreateAsyncScope();
		IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
		var query = new SyncQuery();
		_ = await mediator.SendAsync<SyncQuery, int>(query);

		long outer = Measure(mediator, query);
		long nested;
		using (RequestScopeAccessor.BeginScope(scope.ServiceProvider))
		{
			nested = Measure(mediator, query);
		}

		// A dispatch that enters its scope allocates it (and copies the execution context); one already in it allocates nothing.
		Assert.True(outer > 0);
		Assert.Equal(0, nested);
	}

	[Fact]
	public async Task TryGetHandler_Typed_ReturnsTheTypedDelegate()
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddXRequestHandler<SyncQuery, int, SyncQueryHandler>();
		await using ServiceProvider provider = services.BuildServiceProvider();
		IRequestProvider requests = provider.GetRequiredService<IRequestProvider>();

		Assert.True(requests.TryGetHandler<int>(typeof(SyncQuery), out Func<IServiceProvider, IRequest<int>, CancellationToken, ValueTask<int>>? handler));
		Assert.Equal(42, await handler(provider, new SyncQuery(), CancellationToken.None));
		Assert.False(requests.TryGetHandler<int>(typeof(string), out handler));
		Assert.Null(handler);
		Assert.False(requests.TryGetStreamHandler<int>(typeof(SyncQuery), out Func<IServiceProvider, IStreamRequest<int>, CancellationToken, IAsyncEnumerable<int>>? stream));
		Assert.Null(stream);
	}

	[Fact]
	public void DelegateMembers_AreObsolete()
	{
		MethodInfo[] untyped = [.. typeof(IRequestProvider).GetMethods().Where(method => method.ReturnType == typeof(Delegate))];

		Assert.Equal(4, untyped.Length);
		Assert.All(untyped, method => Assert.NotNull(method.GetCustomAttribute<ObsoleteAttribute>()));
	}

	private static long Measure(IMediator mediator, SyncQuery query)
	{
		long before = GC.GetAllocatedBytesForCurrentThread();
		ValueTask<int> pending = mediator.SendAsync<SyncQuery, int>(query);
		long after = GC.GetAllocatedBytesForCurrentThread();

		Assert.True(pending.IsCompletedSuccessfully);
		return after - before;
	}
}

public sealed record SyncQuery : IRequest<int>;

public sealed class SyncQueryHandler : IRequestHandler<SyncQuery, int>
{
	public ValueTask<int> HandleAsync(SyncQuery request, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult(42);
}
