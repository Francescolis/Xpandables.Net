using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Reading a paged response in JSON Lines: the items through .NET 11 top-level values, the pagination from the response
/// headers (<see cref="PagedJsonLines"/>); a paged JSON body is still read as before.
/// </summary>
public sealed class JsonLinesReadTests
{
	[Fact]
	public void ReadPagination_ReadsTheHeadersAndTheNextLinkToken()
	{
		using HttpResponseMessage response = new();
		response.Headers.TryAddWithoutValidation("X-Total-Count", "42");
		response.Headers.TryAddWithoutValidation("X-Page-Size", "10");
		response.Headers.TryAddWithoutValidation("X-Current-Page", "3");
		response.Headers.TryAddWithoutValidation("Link", "<https://api.test/orders?page=2>; rel=\"prev\", <https://api.test/orders?pageSize=10&continuationToken=a%2Bb%3D>; rel=\"next\"");

		Pagination pagination = PagedJsonLines.ReadPagination(response.Headers);

		Assert.Equal(Pagination.Create(10, 3, "a+b=", 42), pagination);
	}

	[Fact]
	public void ReadPagination_WithoutHeaders_IsEmpty()
	{
		using HttpResponseMessage response = new();

		Assert.Equal(Pagination.Empty, PagedJsonLines.ReadPagination(response.Headers));
	}

	[Theory]
	[InlineData("X-Total-Count", "-1")]
	[InlineData("X-Total-Count", "lots")]
	[InlineData("X-Page-Size", "1e3")]
	public void ReadPagination_MalformedValue_IsLeftUnknown(string header, string value)
	{
		using HttpResponseMessage response = new();
		response.Headers.TryAddWithoutValidation(header, value);

		Assert.Equal(Pagination.Empty, PagedJsonLines.ReadPagination(response.Headers));
	}

	[Theory] // a relative next link (RFC 8288 allows it) lost its token: only an absolute URL was read
	[InlineData("</orders?continuationToken=abc>; rel=\"next\"")]
	[InlineData("<orders?pageSize=10&continuationToken=abc>; rel=\"next\"")]
	[InlineData("<?continuationToken=abc>; rel=\"next\"")]
	[InlineData("<//api.test/orders?continuationToken=abc>; rel=\"next\"")]
	public void ReadPagination_RelativeNextLink_KeepsTheToken(string link)
	{
		using HttpResponseMessage response = new();
		response.Headers.TryAddWithoutValidation("Link", link);

		Assert.Equal("abc", PagedJsonLines.ReadPagination(response.Headers).ContinuationToken);
	}

	[Fact]
	public void ReadPagination_UsesTheGivenTokenParameter()
	{
		using HttpResponseMessage response = new();
		response.Headers.TryAddWithoutValidation("Link", "<https://api.test/orders?after=xyz>; rel=\"next\"");

		Assert.Equal("xyz", PagedJsonLines.ReadPagination(response.Headers, "after").ContinuationToken);
		Assert.Null(PagedJsonLines.ReadPagination(response.Headers).ContinuationToken);
	}

	[Fact]
	public async Task DeserializeAsyncPagedLines_ReadsTheItems_WithTheGivenPagination()
	{
		var stream = new TrackingStream("""{"Id":1}""" + "\n" + """{"Id":2}""" + "\n");
		Pagination known = Pagination.Create(2, 1, "next", 5);

		await using IAsyncPagedEnumerable<Line?> lines = JsonSerializer.DeserializeAsyncPagedLines(stream, LinesContext.Default.Line, known);

		Assert.Equal(known, await lines.GetPaginationAsync());
		Assert.Equal([1, 2], await lines.Select(static line => line!.Id).ToListAsync());
		Assert.True(stream.Disposed);
	}

	[Fact]
	public async Task DeserializeAsyncPagedLines_DisposedUnread_ReleasesTheStream()
	{
		var stream = new TrackingStream("{\"Id\":1}\n");

		IAsyncPagedEnumerable<Line?> lines = JsonSerializer.DeserializeAsyncPagedLines(stream, LinesContext.Default.Line);
		await lines.DisposeAsync();

		Assert.True(stream.Disposed);
	}

	[Fact]
	public async Task ResponseInJsonLines_IsReadWithThePaginationOfItsHeaders()
	{
		using HttpResponseMessage response = new(HttpStatusCode.OK)
		{
			Content = new StringContent("{\"Id\":7}\n{\"Id\":8}\n", Encoding.UTF8, "application/jsonl"),
		};
		response.Headers.TryAddWithoutValidation("X-Total-Count", "2");

		await using IAsyncPagedEnumerable<Line?> lines = response.ReadFromJsonAsAsyncPagedEnumerable(LinesContext.Default.Line);

		Assert.Equal(2, (await lines.GetPaginationAsync()).TotalCount);
		Assert.Equal([7, 8], await lines.Select(static line => line!.Id).ToListAsync());
	}

	[Fact]
	public async Task ResponseInPagedJson_IsReadAsBefore()
	{
		using HttpResponseMessage response = new(HttpStatusCode.OK)
		{
			Content = new StringContent(
				"""{"pagination":{"totalCount":1,"pageSize":1,"currentPage":1,"continuationToken":null},"items":[{"Id":9}]}""",
				Encoding.UTF8,
				"application/json"),
		};
		response.Headers.TryAddWithoutValidation("X-Total-Count", "99"); // not read for a JSON body

		await using IAsyncPagedEnumerable<Line?> paged = response.ReadFromJsonAsAsyncPagedEnumerable(LinesContext.Default.Line);

		Assert.Equal(1, (await paged.GetPaginationAsync()).TotalCount);
		Assert.Equal([9], await paged.Select(static line => line!.Id).ToListAsync());
	}

	[Fact]
	public async Task JsonLinesContent_IsReadAsAStream()
	{
		using StringContent content = new("{\"Id\":1}\n{\"Id\":2}\n{\"Id\":3}\n", Encoding.UTF8, "application/x-ndjson");

		List<int> ids = [];
		await foreach (Line? line in content.ReadFromJsonLinesAsAsyncEnumerable(LinesContext.Default.Line))
		{
			ids.Add(line!.Id);
		}

		Assert.Equal([1, 2, 3], ids);
	}

	public sealed record Line(int Id);

	private sealed class TrackingStream(string text) : MemoryStream(Encoding.UTF8.GetBytes(text))
	{
		public bool Disposed { get; private set; }

		protected override void Dispose(bool disposing)
		{
			Disposed = true;
			base.Dispose(disposing);
		}
	}
}

[JsonSerializable(typeof(JsonLinesReadTests.Line))]
internal sealed partial class LinesContext : JsonSerializerContext;
