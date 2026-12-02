using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Http;

namespace AspNetCore.AsyncPaged.Tests;

/// <summary>
/// Content negotiation of a paged response: JSON Lines (.NET 11 top-level values) when the client asks for it, the items
/// one per line and the pagination known when the response starts in headers; the paged JSON body otherwise.
/// </summary>
public sealed class JsonLinesResultTests
{
	[Theory]
	[InlineData("application/jsonl")]
	[InlineData("application/x-ndjson")]
	[InlineData("application/json;q=0.5, application/jsonl")]
	[InlineData("application/jsonl, application/json")]
	[InlineData("application/json;q=0, application/jsonl")]
	[InlineData("text/html, application/jsonl;q=0.5")]
	[InlineData("application/jsonl, application/json+other")]
	public async Task AcceptingJsonLines_WritesTheItemsOnePerLine_WithThePaginationInHeaders(string accept)
	{
		string token = ContinuationToken.ForOffset(2).Format();
		IAsyncPagedEnumerable<int> page = AsyncEnumerable.Range(1, 2).ToAsyncPagedEnumerable(Pagination.Create(2, 1, token, 5));
		DefaultHttpContext httpContext = Request(accept);

		await new AsyncPagedResult<int>(page, new TestJsonContext()).ExecuteAsync(httpContext);

		Assert.Equal("application/jsonl", httpContext.Response.ContentType);
		Assert.Equal("1\n2\n", Body(httpContext));
		Assert.Equal("5", httpContext.Response.Headers["X-Total-Count"].ToString());
		Assert.Equal("2", httpContext.Response.Headers["X-Page-Size"].ToString());
		Assert.Equal("1", httpContext.Response.Headers["X-Current-Page"].ToString());
		Assert.Equal($"<https://api.example.test/v1/orders?continuationToken={token}>; rel=\"next\"", httpContext.Response.Headers.Link.ToString());
		Assert.Contains("Accept", httpContext.Response.Headers.Vary.ToString(), StringComparison.Ordinal);
	}

	[Fact]
	public async Task UnknownPagination_SendsNoPaginationHeader()
	{
		IAsyncPagedEnumerable<int> page = AsyncEnumerable.Range(1, 3).ToAsyncPagedEnumerable(Pagination.Empty);
		DefaultHttpContext httpContext = Request("application/jsonl");

		await new AsyncPagedResult<int>(page, new TestJsonContext()).ExecuteAsync(httpContext);

		Assert.Equal("1\n2\n3\n", Body(httpContext));
		Assert.False(httpContext.Response.Headers.ContainsKey("X-Total-Count"));
		Assert.False(httpContext.Response.Headers.ContainsKey("X-Page-Size"));
		Assert.False(httpContext.Response.Headers.ContainsKey("X-Current-Page"));
		Assert.Equal(0, httpContext.Response.Headers.Link.Count);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("application/json")]
	[InlineData("*/*")]
	[InlineData("application/jsonl;q=0.5, application/json")]
	[InlineData("application/jsonl;q=0")]
	[InlineData("application/json; charset=utf-8, application/jsonl; q=0.1")] // a JSON with a parameter was not JSON
	[InlineData("application/json;v=2, application/x-ndjson;q=0.2")]
	[InlineData("APPLICATION/JSON, application/jsonl;q=0.9")]
	[InlineData("application/*, application/jsonl;q=0.5")]
	[InlineData("text/html, */*;q=0.8, application/jsonl;q=0.5")]
	public async Task NotAskingForJsonLines_WritesThePagedJsonBody(string? accept)
	{
		IAsyncPagedEnumerable<int> page = AsyncEnumerable.Range(1, 2).ToAsyncPagedEnumerable(Pagination.Create(2, 1, null, 2));
		DefaultHttpContext httpContext = Request(accept);

		await new AsyncPagedResult<int>(page, new TestJsonContext()).ExecuteAsync(httpContext);

		Assert.StartsWith("application/json", httpContext.Response.ContentType, StringComparison.Ordinal);
		using JsonDocument body = JsonDocument.Parse(Body(httpContext));
		Assert.Equal(2, body.RootElement.GetProperty("pagination").GetProperty("totalCount").GetInt32());
		Assert.Equal(2, body.RootElement.GetProperty("items").GetArrayLength());
		Assert.False(httpContext.Response.Headers.ContainsKey("X-Total-Count"));
		Assert.Contains("Accept", httpContext.Response.Headers.Vary.ToString(), StringComparison.Ordinal);
	}

	[Fact]
	public async Task RefusedPage_CarriesNoPaginationHeader()
	{
		DefaultHttpContext httpContext = Request("application/jsonl");

		await new AsyncPagedResult<int>(new RefusedPaged(), new TestJsonContext()).ExecuteAsync(httpContext);

		Assert.Equal(400, httpContext.Response.StatusCode);
		Assert.False(httpContext.Response.Headers.ContainsKey("X-Total-Count"));
		Assert.Equal(0, httpContext.Response.Headers.Link.Count);
	}

	private static DefaultHttpContext Request(string? accept)
	{
		DefaultHttpContext httpContext = new();
		httpContext.Request.Scheme = "https";
		httpContext.Request.Host = new HostString("api.example.test");
		httpContext.Request.PathBase = "/v1";
		httpContext.Request.Path = "/orders";
		if (accept is not null)
		{
			httpContext.Request.Headers.Accept = accept;
		}

		httpContext.Response.Body = new MemoryStream();
		return httpContext;
	}

	private static string Body(HttpContext httpContext) =>
		Encoding.UTF8.GetString(((MemoryStream)httpContext.Response.Body).ToArray());

	// The pagination is known (headers written), then the deferred sequence refuses the client's token.
	private sealed class RefusedPaged : IAsyncPagedEnumerable<int>
	{
		public IAsyncPagedEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
			throw new CursorTokenException("bad token");

		public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
			Task.FromResult(Pagination.Create(2, 1, "next", 5));

		public IAsyncPagedEnumerable<int> WithStrategy(PaginationStrategy strategy) => this;

		public ValueTask DisposeAsync() => ValueTask.CompletedTask;
	}
}
