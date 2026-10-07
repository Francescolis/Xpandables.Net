using System.Diagnostics;
using System.Net;
using System.Rests;
using System.Results;

namespace Social.LoadTest;

/// <summary>The API as one virtual user calls it: every call timed and recorded, a retryable 409 sent again after a
/// short growing pause (10 times at most), anything 5xx or impossible reported as unexpected.</summary>
internal sealed class SocialClient(IRestClient rest, Metrics metrics)
{
	public void Unexpected(string reason) => metrics.Unexpected(reason);

	public async Task<(HttpStatusCode Status, Result Result)> SendAsync<TRequest>(string endpoint, Func<TRequest> request, CancellationToken cancellationToken)
		where TRequest : IRestRequest
	{
		for (int attempt = 0; ; attempt++)
		{
			long start = Stopwatch.GetTimestamp();
			using RestResponse response = await rest.SendAsync(request(), cancellationToken).ConfigureAwait(false);
			HttpStatusCode status = response.Result.StatusCode;
			metrics.Record(endpoint, (int)status, Stopwatch.GetElapsedTime(start));
			if (status == HttpStatusCode.Conflict && response.Result.Extensions.TryGetStringEntry("retryable") == "true")
			{
				if (attempt < 10)
				{
					metrics.Retried();
					await Task.Delay(TimeSpan.FromMilliseconds(25 * (attempt + 1)), cancellationToken).ConfigureAwait(false);
					continue;
				}

				metrics.Unexpected($"{endpoint}: concurrency conflict after {attempt + 1} attempts");
			}

			if ((int)status >= 500)
			{
				metrics.Unexpected($"{endpoint}: {(int)status} {response.Result.Title} {response.Result.Detail}");
			}

			return (status, response.Result);
		}
	}

	public async Task<List<T>> AllPagesAsync<T>(string endpoint, Func<string?, IRestRequestStreamPaged<T>> page, int maxPages, CancellationToken cancellationToken)
		where T : notnull
	{
		List<T> all = [];
		string? after = null;
		for (int index = 0; index < maxPages; index++)
		{
			long start = Stopwatch.GetTimestamp();
			using RestResponse response = await rest.SendAsync(page(after), cancellationToken).ConfigureAwait(false);
			if (response.Result.GetObjectValue() is not IAsyncPagedEnumerable<T?> items)
			{
				metrics.Record(endpoint, (int)response.Result.StatusCode, Stopwatch.GetElapsedTime(start));
				metrics.Unexpected($"{endpoint}: {(int)response.Result.StatusCode} {response.Result.Title}");
				return all;
			}

			await foreach (T? item in items.WithCancellation(cancellationToken).ConfigureAwait(false))
			{
				all.Add(item!);
			}

			Pagination pagination = await items.GetPaginationAsync(cancellationToken).ConfigureAwait(false);
			metrics.Record(endpoint, (int)response.Result.StatusCode, Stopwatch.GetElapsedTime(start));
			after = pagination.ContinuationToken;
			if (after is null)
			{
				break;
			}
		}

		return all;
	}
}
