using System.Optionals;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace System.Net.Benchmarks;

/// <summary>
/// <see cref="Optional{T}"/> against a nullable reference: a binding, an asynchronous binding, and an enumeration.
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class OptionalBenchmarks
{
	private readonly User? _nullable = Data.Jane;
	private readonly Optional<User> _optional = Optional.Some(Data.Jane);

	[BenchmarkCategory("Bind"), Benchmark(Baseline = true)]
	public string? NativeBind() => _nullable?.Name;

	[BenchmarkCategory("Bind"), Benchmark]
	public Optional<string> LibraryBind() => _optional.Bind(static user => user.Name);

	[BenchmarkCategory("BindAsync"), Benchmark(Baseline = true)]
	public async ValueTask<string?> NativeBindAsync() =>
		_nullable is { } user ? await ValueTask.FromResult(user.Name).ConfigureAwait(false) : null;

	[BenchmarkCategory("BindAsync"), Benchmark]
	public ValueTask<Optional<string>> LibraryBindAsync() => _optional.BindAsync(static user => Task.FromResult(user.Name));

	[BenchmarkCategory("Enumerate"), Benchmark(Baseline = true)]
	public int NativeEnumerate() => _nullable is { } user ? user.Id : 0;

	[BenchmarkCategory("Enumerate"), Benchmark]
	public int LibraryEnumerate()
	{
		int id = 0;
		foreach (User user in _optional)
		{
			id = user.Id;
		}

		return id;
	}
}
