using System.Collections.Concurrent;

namespace Social.LoadTest;

public sealed record EndpointStats(string Endpoint, long Count, double P50, double P95, double P99, IReadOnlyDictionary<int, long> Statuses);

/// <summary>Latencies and statuses per endpoint, retries, and unexpected outcomes of one step.</summary>
public sealed class Metrics
{
	private readonly ConcurrentDictionary<string, Recorder> _endpoints = new();
	private readonly ConcurrentQueue<string> _failures = new();
	private long _requests;
	private long _retries;
	private long _unexpected;

	public long Requests => Interlocked.Read(ref _requests);
	public long Retries => Interlocked.Read(ref _retries);
	public long UnexpectedCount => Interlocked.Read(ref _unexpected);
	public IReadOnlyList<string> Failures => [.. _failures];

	public void Record(string endpoint, int status, TimeSpan elapsed)
	{
		_ = Interlocked.Increment(ref _requests);
		_endpoints.GetOrAdd(endpoint, static _ => new Recorder()).Add(status, elapsed.TotalMilliseconds);
	}

	public void Retried() => Interlocked.Increment(ref _retries);

	/// <summary>Counts an unexpected outcome; the first 200 are kept for the report.</summary>
	public void Unexpected(string reason)
	{
		if (Interlocked.Increment(ref _unexpected) <= 200)
		{
			_failures.Enqueue(reason);
		}
	}

	public IReadOnlyList<EndpointStats> Snapshot() =>
		[.. _endpoints.OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => entry.Value.Stats(entry.Key))];

	/// <summary>Nearest-rank percentile of an ascending array.</summary>
	public static double Percentile(double[] sorted, double q) =>
		sorted.Length == 0 ? 0 : sorted[Math.Clamp((int)Math.Ceiling(q * sorted.Length) - 1, 0, sorted.Length - 1)];

	private sealed class Recorder
	{
		private readonly Lock _lock = new();
		private readonly List<double> _latencies = [];
		private readonly Dictionary<int, long> _statuses = [];

		public void Add(int status, double milliseconds)
		{
			lock (_lock)
			{
				_latencies.Add(milliseconds);
				_statuses[status] = _statuses.GetValueOrDefault(status) + 1;
			}
		}

		public EndpointStats Stats(string endpoint)
		{
			lock (_lock)
			{
				double[] sorted = [.. _latencies];
				Array.Sort(sorted);
				return new EndpointStats(endpoint, sorted.Length, Percentile(sorted, 0.50), Percentile(sorted, 0.95), Percentile(sorted, 0.99), new Dictionary<int, long>(_statuses));
			}
		}
	}
}
