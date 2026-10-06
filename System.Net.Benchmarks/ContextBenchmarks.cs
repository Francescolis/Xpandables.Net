using System.Collections.Concurrent;
using System.Net;
using System.States;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using Microsoft.AspNetCore.StaticFiles;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;

namespace System.Net.Benchmarks;

/// <summary>
/// The ambient and infrastructure pieces against what .NET offers: a correlation scope and a request-services scope
/// against an <see cref="AsyncLocal{T}"/> set and restored; a state transition against a field; a decorated service
/// resolved against one built by a hand-written factory; the memory-aware cache against a concurrent dictionary; a MIME
/// type and a status title against ASP.NET Core's.
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class ContextBenchmarks
{
	private static readonly AsyncLocal<CorrelationContext?> NativeCorrelation = new();
	private static readonly AsyncLocal<IServiceProvider?> NativeServices = new();
	private static readonly CorrelationContext Context = new() { CorrelationId = "c-1", CausationId = "c-0" };

	private readonly AsyncLocalCorrelationContextAccessor _accessor = new();
	private readonly FileExtensionContentTypeProvider _contentTypes = new();
	private ServiceProvider _native = null!;
	private ServiceProvider _decorated = null!;
	private Machine _machine = null!;
	private MachineState _on = null!;
	private MachineState _off = null!;
	private MachineState _field = null!;
	private ConcurrentDictionary<string, User> _dictionary = null!;
	private MemoryAwareCache<string, User> _cache = null!;

	[GlobalSetup]
	public void Setup()
	{
		_native = new ServiceCollection().AddTransient<IGreeter>(static _ => new LoudGreeter(new Greeter())).BuildServiceProvider();
		_decorated = new ServiceCollection().AddTransient<IGreeter, Greeter>().XTryDecorate<IGreeter, LoudGreeter>().BuildServiceProvider();
		if (_decorated.GetRequiredService<IGreeter>().Greet() != "HELLO" || _native.GetRequiredService<IGreeter>().Greet() != "HELLO")
		{
			throw new InvalidOperationException("The decorator is not applied.");
		}

		_on = new On();
		_off = new Off();
		_field = _off;
		_machine = new Machine(_off);
		_dictionary = new ConcurrentDictionary<string, User>(StringComparer.Ordinal) { ["jane"] = Data.Jane };
		_cache = new MemoryAwareCache<string, User>();
		_cache.AddOrUpdate("jane", Data.Jane);
	}

	[GlobalCleanup]
	public void Cleanup()
	{
		_native.Dispose();
		_decorated.Dispose();
		_cache.Dispose();
	}

	// ---- Ambient scopes -----------------------------------------------------------------------

	[BenchmarkCategory("CorrelationScope"), Benchmark(Baseline = true)]
	public string? NativeCorrelationScope()
	{
		CorrelationContext? previous = NativeCorrelation.Value;
		NativeCorrelation.Value = Context;
		try
		{
			return NativeCorrelation.Value?.CorrelationId;
		}
		finally
		{
			NativeCorrelation.Value = previous;
		}
	}

	[BenchmarkCategory("CorrelationScope"), Benchmark]
	public string? LibraryCorrelationScope()
	{
		using IDisposable _ = _accessor.BeginScope(Context);
		return _accessor.Current.CorrelationId;
	}

	[BenchmarkCategory("RequestScope"), Benchmark(Baseline = true)]
	public IServiceProvider? NativeRequestScope()
	{
		IServiceProvider? previous = NativeServices.Value;
		NativeServices.Value = _native;
		try
		{
			return NativeServices.Value;
		}
		finally
		{
			NativeServices.Value = previous;
		}
	}

	[BenchmarkCategory("RequestScope"), Benchmark]
	public IServiceProvider? LibraryRequestScope()
	{
		using IDisposable _ = RequestScopeAccessor.BeginScope(_native);
		return RequestScopeAccessor.Current;
	}

	// ---- A state transition -------------------------------------------------------------------

	[BenchmarkCategory("Transition"), Benchmark(Baseline = true)]
	public MachineState NativeTransition() => _field = ReferenceEquals(_field, _on) ? _off : _on;

	[BenchmarkCategory("Transition"), Benchmark]
	public MachineState LibraryTransition()
	{
		_machine.TransitionToState(ReferenceEquals(_machine.CurrentState, _on) ? _off : _on);
		return _machine.CurrentState;
	}

	// ---- A decorated service ------------------------------------------------------------------

	[BenchmarkCategory("Decorator"), Benchmark(Baseline = true)]
	public IGreeter NativeDecorated() => _native.GetRequiredService<IGreeter>();

	[BenchmarkCategory("Decorator"), Benchmark]
	public IGreeter LibraryDecorated() => _decorated.GetRequiredService<IGreeter>();

	// ---- The cache ----------------------------------------------------------------------------

	[BenchmarkCategory("CacheHit"), Benchmark(Baseline = true)]
	public User? NativeCacheHit() => _dictionary.TryGetValue("jane", out User? user) ? user : null;

	[BenchmarkCategory("CacheHit"), Benchmark]
	public User? LibraryCacheHit() => _cache.TryGetValue("jane", out User? user) ? user : null;

	[BenchmarkCategory("CacheSet"), Benchmark(Baseline = true)]
	public void NativeCacheSet() => _dictionary["jane"] = Data.Jane;

	[BenchmarkCategory("CacheSet"), Benchmark]
	public void LibraryCacheSet() => _cache.AddOrUpdate("jane", Data.Jane);

	// ---- Lookups ------------------------------------------------------------------------------

	[BenchmarkCategory("MimeType"), Benchmark(Baseline = true)]
	public string? NativeMimeType() => _contentTypes.TryGetContentType("reports/2026/summary.pdf", out string? type) ? type : null;

	[BenchmarkCategory("MimeType"), Benchmark]
	public string? LibraryMimeType() => MimeTypes.TryGetMimeType("reports/2026/summary.pdf", out string? type) ? type : null;

	[BenchmarkCategory("StatusTitle"), Benchmark(Baseline = true)]
	public string NativeStatusTitle() => ReasonPhrases.GetReasonPhrase(StatusCodes409);

	[BenchmarkCategory("StatusTitle"), Benchmark]
	public string LibraryStatusTitle() => HttpStatusCode.Conflict.Title;

	private const int StatusCodes409 = 409;

	public interface IGreeter
	{
		string Greet();
	}

	public sealed class Greeter : IGreeter
	{
		public string Greet() => "hello";
	}

	public sealed class LoudGreeter(IGreeter inner) : IGreeter
	{
		public string Greet() => inner.Greet().ToUpperInvariant();
	}

	public sealed class Machine(MachineState initial) : StateContext<MachineState>(initial);

	public abstract class MachineState : State<Machine>;

	public sealed class On : MachineState;

	public sealed class Off : MachineState;
}
