using System.Linq.Expressions;
using System.Reflection;

using BenchmarkDotNet.Attributes;

namespace System.Data.Benchmarks;

/// <summary>
/// Compares ways of reading the properties of a compiled-query argument type into the argument
/// array a bound query consumes, on a 12-property filter.
/// </summary>
[MemoryDiagnoser]
[ShortRunJob]
public class ArgsReadBenchmarks
{
	private static readonly WideFilter Filter = new(1m, 2, "three", 4, 5, true, 7L, 8.5, 9, DateTime.UnixEpoch, Guid.Empty, 12);
	private static readonly WideFilterGenerated Generated = new(1m, 2, "three", 4, 5, true, 7L, 8.5, 9, DateTime.UnixEpoch, Guid.Empty, 12);
	private static readonly WideFilterDefault Default = new(1m, 2, "three", 4, 5, true, 7L, 8.5, 9, DateTime.UnixEpoch, Guid.Empty, 12);

	private PropertyInfo[] _properties = null!;
	private Func<WideFilter, object?>[] _compiledGetters = null!;

	[GlobalSetup]
	public void Setup()
	{
		_properties = DataQueryArgs.GetSlots(typeof(WideFilter));
		_compiledGetters = _properties.Select(static p =>
		{
			ParameterExpression args = Expression.Parameter(typeof(WideFilter), "args");
			UnaryExpression body = Expression.Convert(Expression.Property(args, p), typeof(object));
			return Expression.Lambda<Func<WideFilter, object?>>(body, args).Compile();
		}).ToArray();
	}

	[Benchmark(Description = "12 props: PropertyInfo.GetValue")]
	public object?[] Reflection()
	{
		var values = new object?[_properties.Length];
		for (int i = 0; i < values.Length; i++)
		{
			values[i] = _properties[i].GetValue(Filter);
		}

		return values;
	}

	[Benchmark(Description = "12 props: compiled Expression getters")]
	public object?[] CompiledGetters()
	{
		var values = new object?[_compiledGetters.Length];
		for (int i = 0; i < values.Length; i++)
		{
			values[i] = _compiledGetters[i](Filter);
		}

		return values;
	}

	[Benchmark(Description = "12 props: hand-written ReadSlots() override")]
	public object?[] HandWritten() => Filter.ReadSlots();

	[Benchmark(Description = "12 props: default ReadSlots() (compiled once per type)")]
	public object?[] DefaultReader() => ((IDataQueryArgs)Default).ReadSlots();

	[Benchmark(Description = "12 props: [DataQueryArgs] generated ReadSlots()")]
	public object?[] GeneratedReader() => Generated.ReadSlots();
}

[DataQueryArgs]
public sealed partial record WideFilterGenerated(
	decimal P1, int P2, string P3, int P4, int P5, bool P6, long P7, double P8, int P9, DateTime P10, Guid P11, int P12);

public sealed record WideFilterDefault(
	decimal P1, int P2, string P3, int P4, int P5, bool P6, long P7, double P8, int P9, DateTime P10, Guid P11, int P12) : IDataQueryArgs;

public sealed record WideFilter(
	decimal P1, int P2, string P3, int P4, int P5, bool P6, long P7, double P8, int P9, DateTime P10, Guid P11, int P12) : IDataQueryArgs
{
	public object?[] ReadSlots() => [P1, P2, P3, P4, P5, P6, P7, P8, P9, P10, P11, P12];
}
