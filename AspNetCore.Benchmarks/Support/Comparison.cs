namespace AspNetCore.Benchmarks;

/// <summary>Checks, in a benchmark's setup, that both sides answer alike: a benchmark measures a working call.</summary>
internal static class Comparison
{
	/// <summary>The same status, content type and location; the same body when <paramref name="sameBody"/> (a success),
	/// otherwise a body each (problem details, whose members the two sides fill differently).</summary>
	internal static void Check(string name, string native, string library, bool sameBody)
	{
		string nativeHead = native[..native.IndexOf(" body=", StringComparison.Ordinal)];
		string libraryHead = library[..library.IndexOf(" body=", StringComparison.Ordinal)];
		bool bodiesAgree = sameBody ? native == library : !native.EndsWith(" body=", StringComparison.Ordinal) && !library.EndsWith(" body=", StringComparison.Ordinal);
		if (nativeHead != libraryHead || !bodiesAgree)
		{
			throw new InvalidOperationException($"{name}: the two sides differ:\n  native:  {native}\n  library: {library}");
		}
	}
}
