using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

/// <summary>
/// Pins that ordering a pipeline never mutates what the container returned.
/// <para>
/// <c>GetServices</c> hands back the same array to every caller resolving from a scope (and from the
/// root, for singleton behaviors). Sorting that array in place let two concurrent first dispatches
/// interleave their insertion sorts: one behavior ran twice and another not at all, and the
/// corrupted order stayed cached for the scope. The dropped behavior could be authorization or
/// validation.
/// </para>
/// </summary>
public sealed class PipelineOrderingConcurrencyTests
{
	private const int Iterations = 300;

	private static readonly string[] Expected =
		[nameof(Ordered0), nameof(Ordered1), nameof(Ordered2), nameof(Ordered3),
		 nameof(Ordered4), nameof(Ordered5), nameof(Ordered6), nameof(Ordered7)];

	[Fact]
	public void Concurrent_First_Dispatches_Should_Run_Every_Behavior_Once_In_Configured_Order()
	{
		int threads = Math.Clamp(Environment.ProcessorCount, 4, 16);
		int failures = 0;

		for (int iteration = 0; iteration < Iterations && Volatile.Read(ref failures) == 0; iteration++)
		{
			using ServiceProvider provider = BuildProvider();
			using IServiceScope scope = provider.CreateScope();
			using var start = new Barrier(threads);

			Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads }, worker =>
			{
				var request = new OrderedRequest();
				start.SignalAndWait();

				ValueTask<string> dispatch = RequestPipelineCache<OrderedRequest, string>.HandlerAsync(
					scope.ServiceProvider, request, CancellationToken.None);
				_ = dispatch.IsCompletedSuccessfully ? dispatch.Result : dispatch.AsTask().GetAwaiter().GetResult();

				if (!request.Trace.SequenceEqual(Expected))
				{
					Interlocked.Increment(ref failures);
				}
			});
		}

		Assert.Equal(0, failures);
	}

	[Fact]
	public async Task Ordering_Should_Leave_The_Resolved_Services_In_Registration_Order()
	{
		using ServiceProvider provider = BuildProvider();
		using IServiceScope scope = provider.CreateScope();

		IPipelineBehavior<OrderedRequest, string>[] before =
			[.. scope.ServiceProvider.GetServices<IPipelineBehavior<OrderedRequest, string>>()];

		var request = new OrderedRequest();
		await RequestPipelineCache<OrderedRequest, string>.HandlerAsync(scope.ServiceProvider, request, CancellationToken.None);

		IPipelineBehavior<OrderedRequest, string>[] after =
			[.. scope.ServiceProvider.GetServices<IPipelineBehavior<OrderedRequest, string>>()];

		Assert.Equal(Expected, request.Trace);
		Assert.Equal(before.Select(b => b.GetType()), after.Select(b => b.GetType()));
	}

	[Fact]
	public async Task Transient_Behaviors_Should_Be_Resolved_Once_Per_Dispatch()
	{
		CountingBehavior.Reset();
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddXRequestHandler<OrderedRequest, string, OrderedHandler>();
		services.AddTransient<IPipelineBehavior<OrderedRequest, string>, CountingBehavior>();

		// A provider whose GetServices does not return an array exercises the fallback branch.
		using ServiceProvider inner = services.BuildServiceProvider();
		var provider = new NonArrayServiceProvider(inner);

		await RequestPipelineCache<OrderedRequest, string>.HandlerAsync(provider, new OrderedRequest(), CancellationToken.None);

		Assert.Equal(1, CountingBehavior.Constructed);
	}

	private static ServiceProvider BuildProvider()
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddSingleton(new HandlerOptions
		{
			BehaviorOrders = [.. Expected.Select((name, index) => new HandlerOptions.PipelineOrder { PipelineName = name, Order = index })],
			PreBehaviorOrders = [],
			PostBehaviorOrders = []
		});
		services.AddXRequestHandler<OrderedRequest, string, OrderedHandler>();

		// Registered in reverse so that ordering has to move every element.
		services.AddXPipelineBehavior<OrderedRequest, string, Ordered7>();
		services.AddXPipelineBehavior<OrderedRequest, string, Ordered6>();
		services.AddXPipelineBehavior<OrderedRequest, string, Ordered5>();
		services.AddXPipelineBehavior<OrderedRequest, string, Ordered4>();
		services.AddXPipelineBehavior<OrderedRequest, string, Ordered3>();
		services.AddXPipelineBehavior<OrderedRequest, string, Ordered2>();
		services.AddXPipelineBehavior<OrderedRequest, string, Ordered1>();
		services.AddXPipelineBehavior<OrderedRequest, string, Ordered0>();
		return services.BuildServiceProvider();
	}

	public sealed class OrderedRequest : IRequest<string>
	{
		public List<string> Trace { get; } = [];
	}

	public sealed class OrderedHandler : IRequestHandler<OrderedRequest, string>
	{
		public ValueTask<string> HandleAsync(OrderedRequest request, CancellationToken ct) => ValueTask.FromResult("done");
	}

	public abstract class OrderedBehaviorBase : IPipelineBehavior<OrderedRequest, string>
	{
		public ValueTask<string> HandleAsync(OrderedRequest request, RequestHandler<string> next, CancellationToken ct)
		{
			ArgumentNullException.ThrowIfNull(request);
			ArgumentNullException.ThrowIfNull(next);
			request.Trace.Add(GetType().Name);
			return next();
		}
	}

	public sealed class Ordered0 : OrderedBehaviorBase;
	public sealed class Ordered1 : OrderedBehaviorBase;
	public sealed class Ordered2 : OrderedBehaviorBase;
	public sealed class Ordered3 : OrderedBehaviorBase;
	public sealed class Ordered4 : OrderedBehaviorBase;
	public sealed class Ordered5 : OrderedBehaviorBase;
	public sealed class Ordered6 : OrderedBehaviorBase;
	public sealed class Ordered7 : OrderedBehaviorBase;

	public sealed class CountingBehavior : IPipelineBehavior<OrderedRequest, string>
	{
		private static int s_constructed;

		public CountingBehavior() => Interlocked.Increment(ref s_constructed);

		public static int Constructed => Volatile.Read(ref s_constructed);

		public static void Reset() => Interlocked.Exchange(ref s_constructed, 0);

		public ValueTask<string> HandleAsync(OrderedRequest request, RequestHandler<string> next, CancellationToken ct)
		{
			ArgumentNullException.ThrowIfNull(next);
			return next();
		}
	}

	/// <summary>
	/// Returns services as a lazily enumerated sequence, as third-party containers may.
	/// </summary>
	private sealed class NonArrayServiceProvider(IServiceProvider inner) : IServiceProvider
	{
		public object? GetService(Type serviceType)
		{
			object? service = inner.GetService(serviceType);
			if (service is not Array array || !serviceType.IsGenericType
				|| serviceType.GetGenericTypeDefinition() != typeof(IEnumerable<>))
			{
				return service;
			}

			// Skip(0) over a typed array yields a typed, non-array sequence.
			return typeof(Enumerable).GetMethod(nameof(Enumerable.Skip))!
				.MakeGenericMethod(serviceType.GetGenericArguments()[0])
				.Invoke(null, [array, 0]);
		}
	}
}
