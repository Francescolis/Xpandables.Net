using Social.LoadTest;

namespace Social.LoadTest.Tests;

public sealed class MetricsTests
{
	[Fact]
	public void Percentiles_AreNearestRank()
	{
		double[] sorted = [.. Enumerable.Range(1, 100).Select(i => (double)i)];

		Assert.Equal(50, Metrics.Percentile(sorted, 0.50));
		Assert.Equal(95, Metrics.Percentile(sorted, 0.95));
		Assert.Equal(99, Metrics.Percentile(sorted, 0.99));
		Assert.Equal(1, Metrics.Percentile([1d], 0.99));
	}

	[Fact]
	public void Record_GroupsByEndpoint_AndCountsStatuses()
	{
		var metrics = new Metrics();
		metrics.Record("GET /users", 200, TimeSpan.FromMilliseconds(10));
		metrics.Record("GET /users", 200, TimeSpan.FromMilliseconds(30));
		metrics.Record("GET /users", 409, TimeSpan.FromMilliseconds(20));

		EndpointStats stats = Assert.Single(metrics.Snapshot());
		Assert.Equal(3, stats.Count);
		Assert.Equal(2, stats.Statuses[200]);
		Assert.Equal(20, stats.P50);
		Assert.Equal(3, metrics.Requests);
	}
}
