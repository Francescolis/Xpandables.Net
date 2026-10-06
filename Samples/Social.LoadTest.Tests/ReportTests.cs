using Social.LoadTest;

namespace Social.LoadTest.Tests;

public sealed class ReportTests
{
	[Fact]
	public void Summarize_GroupsProblemsByKind_MostFrequentFirst()
	{
		(string Kind, int Count)[] summary = [.. Report.Summarize([
			"user 12 misses friendship-ended",
			"user 7 misses friendship-ended",
			"POST /accounts: 500 Internal Server Error",
			"user 3 misses friendship-ended",
		])];

		Assert.Equal([("user # misses friendship-ended", 3), ("POST /accounts: # Internal Server Error", 1)], summary);
	}
}
