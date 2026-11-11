using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace System.AsyncPaged.Tests;

/// <summary>The paged JSON reader (spec D7): a bounded header, unknown root properties skipped, names in any casing, negative
/// counts refused, one enumeration.</summary>
public sealed class PagedJsonReaderHardeningTests
{
	private static readonly JsonTypeInfo<int> s_int = TestItemJsonContext.Default.Int32;

	private static IAsyncPagedEnumerable<int> Read(string body, PagedJsonReaderOptions? options = null) =>
		JsonSerializer.DeserializeAsyncPagedEnumerable(new MemoryStream(Encoding.UTF8.GetBytes(body)), s_int, readerOptions: options);

	[Fact] // the header buffer is bounded
	public async Task HeaderLongerThanTheLimit_IsAJsonException()
	{
		IAsyncPagedEnumerable<int> sut = Read("{\"meta\":\"" + new string('x', 2000) + "\",\"items\":[1]}", new PagedJsonReaderOptions { MaxHeaderBytes = 1024 });

		JsonException exception = await Assert.ThrowsAsync<JsonException>(() => sut.GetPaginationAsync());

		Assert.Contains("MaxHeaderBytes", exception.Message, StringComparison.Ordinal);
	}

	[Fact] // a header that never ends is refused once the limit is read, not buffered to the end of the stream
	public async Task HeaderWithoutEnd_IsRefusedAtTheLimit()
	{
		IAsyncPagedEnumerable<int> sut = Read("{\"meta\":\"" + new string('x', 100_000), new PagedJsonReaderOptions { MaxHeaderBytes = 8192 });

		await Assert.ThrowsAsync<JsonException>(() => sut.GetPaginationAsync());
	}

	[Theory] // the header is the bytes before the items array: exactly the limit is accepted, one more is refused
	[InlineData(0, true)]
	[InlineData(1, false)]
	public async Task Header_AtTheLimit_IsAccepted_OneByteMore_IsRefused(int excess, bool accepted)
	{
		const string Prefix = "{\"meta\":\"";
		const string Suffix = "\",\"items\":";
		const int Limit = 200;
		string body = Prefix + new string('x', Limit - Prefix.Length - Suffix.Length + excess) + Suffix + "[1]}";
		IAsyncPagedEnumerable<int> sut = Read(body, new PagedJsonReaderOptions { MaxHeaderBytes = Limit });

		if (accepted)
		{
			Assert.Equal([1], await sut.ToListAsync());
		}
		else
		{
			await Assert.ThrowsAsync<JsonException>(() => sut.GetPaginationAsync());
		}
	}

	[Fact]
	public async Task HeaderWithinTheLimit_IsRead_WhateverTheItemsLength()
	{
		string items = string.Join(",", Enumerable.Range(0, 5000));
		IAsyncPagedEnumerable<int> sut = Read("{\"pagination\":{\"totalCount\":5000},\"items\":[" + items + "]}", new PagedJsonReaderOptions { MaxHeaderBytes = 64 });

		Assert.Equal(5000, (await sut.GetPaginationAsync()).TotalCount);
		Assert.Equal(5000, (await sut.ToListAsync()).Count);
	}

	[Fact]
	public void MaxHeaderBytes_ZeroOrNegative_Throws()
	{
		Assert.Throws<ArgumentOutOfRangeException>(() => new PagedJsonReaderOptions { MaxHeaderBytes = 0 });
		Assert.Equal(1024 * 1024, PagedJsonReaderOptions.Default.MaxHeaderBytes);
	}

	[Theory] // any root property other than pagination and items is skipped
	[InlineData("{\"meta\":{\"a\":[1,{\"b\":null}]},\"items\":[1,2]}")]
	[InlineData("{\"pagination\":{\"totalCount\":2},\"links\":[\"x\"],\"items\":[1,2]}")]
	[InlineData("{\"version\":2,\"pagination\":{\"totalCount\":2},\"items\":[1,2]}")]
	public async Task UnknownRootProperties_AreSkipped(string body) => Assert.Equal([1, 2], await Read(body).ToListAsync());

	[Theory]
	[InlineData("{\"Pagination\":{\"totalCount\":2},\"Items\":[1,2]}")]
	[InlineData("{\"PAGINATION\":{\"totalCount\":2},\"ITEMS\":[1,2]}")]
	[InlineData("{\"pagin\\u0061tion\":{\"totalCount\":2},\"it\\u0065ms\":[1,2]}")]
	[InlineData("{\"\\u0050agination\":{\"totalCount\":2},\"\\u0049TEMS\":[1,2]}")]
	public async Task PaginationAndItems_AreMatchedInAnyCasing(string body)
	{
		IAsyncPagedEnumerable<int> sut = Read(body);

		Assert.Equal(2, (await sut.GetPaginationAsync()).TotalCount);
		Assert.Equal([1, 2], await sut.ToListAsync());
	}

	[Fact]
	public async Task TwoPaginations_AreAJsonException() =>
		await Assert.ThrowsAsync<JsonException>(() => Read("{\"pagination\":{},\"Pagination\":{},\"items\":[]}").GetPaginationAsync());

	[Theory]
	[InlineData("totalCount")]
	[InlineData("pageSize")]
	[InlineData("currentPage")]
	public async Task NegativeCount_IsAJsonException(string member) =>
		await Assert.ThrowsAsync<JsonException>(() => Read("{\"pagination\":{\"" + member + "\":-1},\"items\":[]}").GetPaginationAsync());

	[Fact] // a second enumeration is refused, not silently empty
	public async Task SecondEnumeration_IsAnInvalidOperationException()
	{
		IAsyncPagedEnumerable<int> sut = Read("{\"items\":[1,2]}");

		Assert.Equal([1, 2], await sut.ToListAsync());
		await Assert.ThrowsAsync<InvalidOperationException>(() => sut.ToListAsync().AsTask());
	}

	[Theory] // the header parse resumes where the previous read left it: one byte per read stays linear
	[InlineData(false, false)]
	[InlineData(false, true)]
	[InlineData(true, false)]
	[InlineData(true, true)]
	public async Task Header_ReadOneBytePerRead_IsParsedOnce(bool nearTheLimit, bool throughAPipeReader)
	{
		StringBuilder header = new("{");
		for (int index = 0; nearTheLimit && header.Length < PagedJsonReaderOptions.Default.MaxHeaderBytes - 200; index++)
		{
			_ = header.Append("\"m").Append(index).Append("\":{\"a\":[1,\"}\"]},");
		}

		_ = header.Append("\"Pagination\":{\"totalCount\":3},\"items\":");
		var stream = new OneBytePerRead(Encoding.UTF8.GetBytes(header + "[1,2,3]}"));
		IAsyncPagedEnumerable<int> sut = throughAPipeReader
			? JsonSerializer.DeserializeAsyncPagedEnumerable(System.IO.Pipelines.PipeReader.Create(stream), s_int)
			: JsonSerializer.DeserializeAsyncPagedEnumerable(stream, s_int);

		// The reads complete synchronously: the parse runs on another thread so that the budget can end the test.
		Pagination pagination = await Task.Run(() => sut.GetPaginationAsync()).WaitAsync(TimeSpan.FromSeconds(20));

		Assert.Equal(3, pagination.TotalCount);
		Assert.Equal([1, 2, 3], await sut.ToListAsync());
	}

	// A stream that returns one byte per read.
	private sealed class OneBytePerRead(byte[] data) : Stream
	{
		private int _position;

		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException();
		public override long Position
		{
			get => throw new NotSupportedException();
			set => throw new NotSupportedException();
		}

		public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

		public override int Read(Span<byte> buffer)
		{
			if (_position == data.Length || buffer.IsEmpty)
			{
				return 0;
			}

			buffer[0] = data[_position++];
			return 1;
		}

		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
			new(Read(buffer.Span));

		public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
			Task.FromResult(Read(buffer.AsSpan(offset, count)));

		public override void Flush()
		{
		}

		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

		public override void SetLength(long value) => throw new NotSupportedException();

		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
	}
}
