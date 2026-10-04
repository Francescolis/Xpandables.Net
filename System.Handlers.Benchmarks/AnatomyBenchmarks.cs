using BenchmarkDotNet.Attributes;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Benchmarks;

/// <summary>
/// The parts of one mediator request, timed one by one: entering and leaving the ambient scope, resolving the handler,
/// the three behavior lists (empty, then with three behaviors) and the pipeline options.
/// </summary>
[MemoryDiagnoser]
public class AnatomyBenchmarks
{
	private ServiceProvider _root = null!;
	private ServiceProvider _rootWithBehaviors = null!;
	private AsyncServiceScope _scope;
	private AsyncServiceScope _scopeWithBehaviors;

	[GlobalSetup]
	public void Setup()
	{
		_root = Container.Build();
		_rootWithBehaviors = Container.Build(behaviors: 3);
		_scope = _root.CreateAsyncScope();
		_scopeWithBehaviors = _rootWithBehaviors.CreateAsyncScope();
	}

	[GlobalCleanup]
	public async Task CleanupAsync()
	{
		await _scope.DisposeAsync().ConfigureAwait(false);
		await _scopeWithBehaviors.DisposeAsync().ConfigureAwait(false);
		await _root.DisposeAsync().ConfigureAwait(false);
		await _rootWithBehaviors.DisposeAsync().ConfigureAwait(false);
	}

	[Benchmark]
	public void AmbientScope() => RequestScopeAccessor.BeginScope(_scope.ServiceProvider).Dispose();

	/// <summary>
	/// The scope entered inside an async method and left to the method's own context restoration: one write, no
	/// restore write.
	/// </summary>
	[Benchmark]
	public Task AmbientScopeRestoredByTheAsyncMethod() => EnterAsync(_scope.ServiceProvider);

	[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
		Justification = "Measured: the async method restores the caller's context, which ends the scope.")]
	private static async Task EnterAsync(IServiceProvider provider)
	{
		_ = RequestScopeAccessor.BeginScope(provider);
		await Task.CompletedTask.ConfigureAwait(false);
	}

	/// <summary>The scope kept to be disposed if the work completes asynchronously, not when it completes synchronously.</summary>
	[Benchmark]
	public ValueTask<int> AmbientScopeKeptForAnAsynchronousCompletion() => KeepAsync(_scope.ServiceProvider);

	[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
		Justification = "Measured: disposed on the asynchronous path only.")]
	private static async ValueTask<int> KeepAsync(IServiceProvider provider)
	{
		IDisposable scope = RequestScopeAccessor.BeginScope(provider);
		ValueTask<int> pending = ValueTask.FromResult(1);
		if (pending.IsCompletedSuccessfully)
		{
			return pending.Result;
		}

		using (scope)
		{
			return await pending.ConfigureAwait(false);
		}
	}

	[Benchmark]
	public ValueTask<int> AmbientScopeDiscardedThenChecked() => DiscardThenCheckAsync(_scope.ServiceProvider);

	[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
		Justification = "Measured: ended by the method builder.")]
	private static async ValueTask<int> DiscardThenCheckAsync(IServiceProvider provider)
	{
		_ = RequestScopeAccessor.BeginScope(provider);
		ValueTask<int> pending = ValueTask.FromResult(1);
		if (pending.IsCompletedSuccessfully)
		{
			return pending.Result;
		}

		return await pending.ConfigureAwait(false);
	}

	[Benchmark]
	public ValueTask<int> AmbientScopeHandedToTheAsynchronousPath() => HandOverAsync(_scope.ServiceProvider);

	[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
		Justification = "Measured: ended by the method builder, or disposed by the asynchronous path.")]
	private static async ValueTask<int> HandOverAsync(IServiceProvider provider)
	{
		IDisposable scope = RequestScopeAccessor.BeginScope(provider);
		ValueTask<int> pending = ValueTask.FromResult(1);
		return pending.IsCompletedSuccessfully
			? pending.Result
			: await CompleteInScopeAsync(pending, scope).ConfigureAwait(false);
	}

	private static async ValueTask<int> CompleteInScopeAsync(ValueTask<int> pending, IDisposable scope)
	{
		using (scope)
		{
			return await pending.ConfigureAwait(false);
		}
	}

	[Benchmark]
	public object Handler() => _scope.ServiceProvider.GetRequiredService<IRequestHandler<GetOrder, Order>>();

	[Benchmark]
	public int ThreeEmptyBehaviorLists()
	{
		IServiceProvider provider = _scope.ServiceProvider;
		return provider.GetServices<IPipelineBehavior<GetOrder, Order>>().Count()
			+ provider.GetServices<IPipelinePreBehavior<GetOrder>>().Count()
			+ provider.GetServices<IPipelinePostBehavior<GetOrder, Order>>().Count();
	}

	[Benchmark]
	public int BehaviorListOfThree() =>
		_scopeWithBehaviors.ServiceProvider.GetServices<IPipelineBehavior<GetOrder, Order>>().Count();

	[Benchmark]
	public object? Options() => _scopeWithBehaviors.ServiceProvider.GetService<HandlerOptions>();
}
