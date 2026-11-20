using System.Net;
using System.Text;

namespace System.Rests.Tests;

/// <summary>
/// A paged stream request that asks for JSON Lines (<see cref="RestSettings.ContentType.JsonLines"/>) gets the items one
/// per line and the pagination of the response headers; a stream request reads a JSON Lines answer as well.
/// </summary>
public sealed class RestJsonLinesTests
{
	[Fact]
	public async Task PagedRequest_AsksForJsonLines_AndReadsThePaginationOfTheHeaders()
	{
		string? accept = null;
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler((request, _) =>
		{
			accept = request.Headers.Accept.ToString();
			var response = new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new StringContent("{\"Id\":1}\n{\"Id\":2}\n", Encoding.UTF8, "application/jsonl"),
			};
			response.Headers.TryAddWithoutValidation("X-Total-Count", "5");
			response.Headers.TryAddWithoutValidation("X-Page-Size", "2");
			response.Headers.TryAddWithoutValidation("X-Current-Page", "1");
			response.Headers.TryAddWithoutValidation("Link", "<http://stub/rows?continuationToken=t2>; rel=\"next\"");
			return Task.FromResult(response);
		}));

		using RestResponse response = await client.SendAsync(new PagedRowLinesRequest());
		var rows = (IAsyncPagedEnumerable<Row?>)response.Result.GetObjectValue()!;

		Assert.Equal("application/jsonl", accept);
		Assert.Equal(Pagination.Create(2, 1, "t2", 5), await rows.GetPaginationAsync());
		Assert.Equal([1, 2], await rows.Select(static row => row!.Id).ToListAsync());
	}

	[Fact]
	public async Task PagedRequest_JsonBody_IsReadAsBefore()
	{
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler(static _ => new HttpResponseMessage(HttpStatusCode.OK)
		{
			Content = new StringContent(
				"""{"pagination":{"totalCount":1,"pageSize":1,"currentPage":1,"continuationToken":null},"items":[{"Id":3}]}""",
				Encoding.UTF8,
				"application/json"),
		}));

		using RestResponse response = await client.SendAsync(new PagedRowLinesRequest());
		var rows = (IAsyncPagedEnumerable<Row?>)response.Result.GetObjectValue()!;

		Assert.Equal(1, (await rows.GetPaginationAsync()).TotalCount);
		Assert.Equal([3], await rows.Select(static row => row!.Id).ToListAsync());
	}

	[Fact]
	public async Task StreamRequest_ReadsAJsonLinesAnswer()
	{
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler(static _ => new HttpResponseMessage(HttpStatusCode.OK)
		{
			Content = new StringContent("{\"Id\":4}\n{\"Id\":5}\n", Encoding.UTF8, "application/x-ndjson"),
		}));

		using RestResponse response = await client.SendAsync(new StreamRowLinesRequest());
		var rows = (IAsyncEnumerable<Row?>)response.Result.GetObjectValue()!;

		Assert.Equal([4, 5], await rows.Select(static row => row!.Id).ToListAsync());
	}
}

[RestGet("/rows", Accept = RestSettings.ContentType.JsonLines)]
public sealed partial class PagedRowLinesRequest : IRestRequestStreamPaged<Row>;

[RestGet("/rows", Accept = RestSettings.ContentType.JsonLines)]
public sealed partial class StreamRowLinesRequest : IRestRequestStream<Row>;
