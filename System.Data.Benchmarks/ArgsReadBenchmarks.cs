using BenchmarkDotNet.Attributes;

namespace System.Data.Benchmarks;

/// <summary>
/// Reads the properties of a 12-property compiled-query argument type into the argument array a
/// bound query consumes: the generated <c>ReadSlots()</c> against a hand-written one.
/// </summary>
[MemoryDiagnoser]
[ShortRunJob]
public class ArgsReadBenchmarks
{
	private static readonly WideFilter Filter = new(1m, 2, "three", 4, 5, true, 7L, 8.5, 9, DateTime.UnixEpoch, Guid.Empty, 12);
	private static readonly WideFilterGenerated Generated = new(1m, 2, "three", 4, 5, true, 7L, 8.5, 9, DateTime.UnixEpoch, Guid.Empty, 12);

	[Benchmark(Description = "12 props: hand-written ReadSlots() override")]
	public object?[] HandWritten() => Filter.ReadSlots();

	[Benchmark(Description = "12 props: [DataQueryArgs] generated ReadSlots()")]
	public object?[] GeneratedReader() => Generated.ReadSlots();
}

[DataQueryArgs]
public sealed partial record WideFilterGenerated(
	decimal P1, int P2, string P3, int P4, int P5, bool P6, long P7, double P8, int P9, DateTime P10, Guid P11, int P12);


[DataQueryArgs]
public sealed partial record WideFilter(
	decimal P1, int P2, string P3, int P4, int P5, bool P6, long P7, double P8, int P9, DateTime P10, Guid P11, int P12)
{
	public object?[] ReadSlots() => [P1, P2, P3, P4, P5, P6, P7, P8, P9, P10, P11, P12];
}
