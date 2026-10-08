using System.Collections.Generic;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace System.AsyncPaged.Tests;

/// <summary>
/// The paged reader must not depend on how the transport chops the body: wherever a read ends, even after every
/// byte, all the items and the pagination arrive. The body is frozen, <c>{"pagination":{…},"items":[…]}</c> with
/// an optional pagination first and the items last; any other shape is a <see cref="JsonException"/>.
/// </summary>
public sealed class JsonPagedChunkedReadTests
{
    private static readonly JsonTypeInfo<JsonExtensionsTests.TestItem> s_typeInfo =
        (JsonTypeInfo<JsonExtensionsTests.TestItem>)TestItemJsonContext.Default
            .GetTypeInfo(typeof(JsonExtensionsTests.TestItem))!;

    private const string PaginationJson =
        """{"totalCount":3,"pageSize":3,"currentPage":1,"continuationToken":null}""";

    private const string ItemsJson = """[{"Id":1,"Name":"Alice"},{"Id":2,"Name":"Bob"},{"Id":3,"Name":"Carol"}]""";

    private const string Payload = """{"pagination":""" + PaginationJson + ""","items":""" + ItemsJson + "}";

    private const string SpacedPayload =
        " \r\n{ \"pagination\" : " + PaginationJson + " ,\n \"items\" : [ {\"Id\":1,\"Name\":\"Alice\"} ,\n {\"Id\":2,\"Name\":\"Bob\"}, {\"Id\":3,\"Name\":\"Carol\"} ] \n}\r\n ";

    public static TheoryData<int> EverySplitPoint
    {
        get
        {
            TheoryData<int> data = [];

            // Every byte offset of the body: wherever the transport cuts, all items must arrive.
            for (int split = 1; split < Encoding.UTF8.GetByteCount(Payload); split++)
            {
                data.Add(split);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(EverySplitPoint))]
    public async Task Items_survive_a_split_anywhere_in_the_body(int firstChunkLength)
    {
        byte[] body = Encoding.UTF8.GetBytes(Payload);
        Assert.True(firstChunkLength < body.Length);

        var pipe = new Pipe();

        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> deserialized =
            JsonSerializer.DeserializeAsyncPagedEnumerable(pipe.Reader, s_typeInfo);

        // Feed the body in two writes with a flush between them, so the reader is guaranteed to
        // observe a buffer boundary in the middle — what a chunked HTTP response does.
        Task writer = Task.Run(async () =>
        {
            await pipe.Writer.WriteAsync(body.AsMemory(0, firstChunkLength));
            await pipe.Writer.FlushAsync();
            await Task.Yield();
            await pipe.Writer.WriteAsync(body.AsMemory(firstChunkLength));
            await pipe.Writer.CompleteAsync();
        });

        List<int> ids = await ReadIdsAsync(deserialized);
        await writer;

        Assert.Equal([1, 2, 3], ids);
    }

    public static TheoryData<int, bool> EverySplitPointBothOrders
    {
        get
        {
            TheoryData<int, bool> data = [];

            for (int split = 1; split < Encoding.UTF8.GetByteCount(Payload); split++)
            {
                data.Add(split, true);
                data.Add(split, false);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(EverySplitPointBothOrders))]
    public async Task Pagination_and_items_survive_a_split_anywhere_in_the_body(int firstReadLength, bool paginationFirst)
    {
        // The stream hands out exactly firstReadLength bytes on its first read, so the reader observes the
        // boundary at that offset whatever the scheduling.
        PipeReader reader = PipeReader.Create(new SplitStream(Encoding.UTF8.GetBytes(Payload), firstReadLength));
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut =
            JsonSerializer.DeserializeAsyncPagedEnumerable(reader, s_typeInfo);

        Pagination pagination = paginationFirst ? await sut.GetPaginationAsync() : default;
        List<int> ids = await ReadIdsAsync(sut);
        if (!paginationFirst)
        {
            pagination = await sut.GetPaginationAsync();
        }

        Assert.Equal(3, pagination.TotalCount);
        Assert.Equal(3, pagination.PageSize);
        Assert.Equal([1, 2, 3], ids);
    }

    [Theory]
    [MemberData(nameof(EverySplitPoint))]
    public async Task PaginationRequestedMidEnumeration_KeepsEveryItem(int firstReadLength)
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new SplitStream(Encoding.UTF8.GetBytes(Payload), firstReadLength), s_typeInfo);

        var ids = new List<int>();
        Pagination pagination;
        await using (IAsyncPagedEnumerator<JsonExtensionsTests.TestItem?> enumerator = sut.GetAsyncEnumerator())
        {
            Assert.True(await enumerator.MoveNextAsync());
            ids.Add(enumerator.Current!.Id);
            pagination = await sut.GetPaginationAsync();
            while (await enumerator.MoveNextAsync())
            {
                ids.Add(enumerator.Current!.Id);
            }
        }

        Assert.Equal(3, pagination.TotalCount);
        Assert.Equal([1, 2, 3], ids);
    }

    /// <summary>
    /// One byte per read puts a read boundary everywhere at once, around the closing brace the reader holds back
    /// from System.Text.Json included; whitespace around every token exercises the brace followed by blanks.
    /// </summary>
    [Theory]
    [InlineData(Payload)]
    [InlineData(SpacedPayload)]
    public async Task Pagination_and_items_survive_reads_of_one_byte(string body)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(body);
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut =
            JsonSerializer.DeserializeAsyncPagedEnumerable(new SplitStream(bytes, EveryOffset(bytes.Length)), s_typeInfo);

        Pagination pagination = await sut.GetPaginationAsync();
        List<int> ids = await ReadIdsAsync(sut);

        Assert.Equal(3, pagination.TotalCount);
        Assert.Equal([1, 2, 3], ids);
    }

    [Fact]
    public async Task RootArray_WithTopLevelValues_SurvivesReadsOfOneByte()
    {
        byte[] bytes = Encoding.UTF8.GetBytes(ItemsJson);
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new SplitStream(bytes, EveryOffset(bytes.Length)), topLevelValues: true, s_typeInfo);

        Assert.Equal([1, 2, 3], await ReadIdsAsync(sut));
        Assert.Equal(Pagination.Empty, await sut.GetPaginationAsync());
    }

    [Fact]
    public async Task ItemsWithoutPagination_HaveAnEmptyPagination()
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream(Encoding.UTF8.GetBytes("""{"items":""" + ItemsJson + "}")), s_typeInfo);

        Assert.Equal(Pagination.Empty, await sut.GetPaginationAsync());
        Assert.Equal([1, 2, 3], await ReadIdsAsync(sut));
    }

    [Fact]
    public async Task PaginationWithoutItems_HasNoItems()
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream(Encoding.UTF8.GetBytes("""{"pagination":""" + PaginationJson + "}")), s_typeInfo);

        Assert.Empty(await ReadIdsAsync(sut));
        Assert.Equal(3, (await sut.GetPaginationAsync()).TotalCount);
    }

    [Fact] // a root array is not a paged body unless topLevelValues is set
    public async Task RootArray_WithoutTopLevelValues_Throws()
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream("""[{"Id":1,"Name":"Alice"}]"""u8.ToArray()), s_typeInfo);

        JsonException exception = await Assert.ThrowsAsync<JsonException>(() => ReadIdsAsync(sut));

        Assert.Contains("\"items\"", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Shapes the header rejects: the pagination request and the enumeration both report them, since both read the
    /// header.
    /// </summary>
    [Theory]
    [InlineData("""{"meta":{},"items":[]}""")]
    [InlineData("""{"pagination":""" + PaginationJson + ""","meta":1,"items":[]}""")]
    [InlineData("""{"pagination":""" + PaginationJson + ""","pagination":""" + PaginationJson + ""","items":[]}""")]
    [InlineData("""{"items":{"items":[1]}}""")]
    [InlineData("""{"items":null}""")]
    public async Task BodyNotInThePagedFormat_IsAJsonException(string body)
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream(Encoding.UTF8.GetBytes(body)), s_typeInfo);

        await Assert.ThrowsAsync<JsonException>(() => sut.GetPaginationAsync());
        await Assert.ThrowsAsync<JsonException>(() => ReadIdsAsync(sut));
    }

    /// <summary>
    /// The items are last: a pagination after them is not read. The header has none, so a pagination requested
    /// first is <see cref="Pagination.Empty"/>; the enumeration reports the content after the items array.
    /// </summary>
    [Fact]
    public async Task PaginationAfterTheItems_IsAJsonExceptionOfTheEnumeration()
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream(Encoding.UTF8.GetBytes("""{"items":""" + ItemsJson + ""","pagination":""" + PaginationJson + "}")),
            s_typeInfo);

        Assert.Equal(Pagination.Empty, await sut.GetPaginationAsync());
        await Assert.ThrowsAsync<JsonException>(() => ReadIdsAsync(sut));
    }

    [Theory]
    [InlineData("""{"items":[]}x""")]
    [InlineData("""{"items":[]}}""")]
    [InlineData("""{"items":[]""")]
    [InlineData("""{"items":[{"Id":1,"Name":"Alice"}""")]
    public async Task ContentAfterTheBodyOrATruncatedBody_IsAJsonException(string body)
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream(Encoding.UTF8.GetBytes(body)), s_typeInfo);

        await Assert.ThrowsAsync<JsonException>(() => ReadIdsAsync(sut));
    }

    private const string MalformedItemPayload =
        """{"pagination":""" + PaginationJson + ""","items":[{"Id":1,"Name":"Alice"},{"Id":"x","Name":"Bob"}]}""";

    [Fact] // a failure is kept: a later enumeration reports it again; the pagination read before it stays available
    public async Task MalformedItem_IsReportedToEveryEnumeration_AndThePaginationIsKept()
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream(Encoding.UTF8.GetBytes(MalformedItemPayload)), s_typeInfo);

        await Assert.ThrowsAsync<JsonException>(() => ReadIdsAsync(sut));
        await Assert.ThrowsAsync<JsonException>(() => ReadIdsAsync(sut));
        Assert.Equal(3, (await sut.GetPaginationAsync()).TotalCount);
    }

    [Fact]
    public async Task MalformedPagination_IsReportedByThePaginationAndTheItems()
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream(Encoding.UTF8.GetBytes("""{"pagination":{"pageSize":"three"},"items":""" + ItemsJson + "}")),
            s_typeInfo);

        await Assert.ThrowsAsync<JsonException>(() => ReadIdsAsync(sut));
        await Assert.ThrowsAsync<JsonException>(() => sut.GetPaginationAsync());
    }

    [Theory] // the members in any casing, other members skipped, a missing member read as its default
    [InlineData("""{"TotalCount":3,"PageSize":3,"CurrentPage":1,"ContinuationToken":"next","IsUnknown":false,"Skip":0,"TotalPages":1}""", 3, 3, 1, "next")]
    [InlineData("""{"PAGESIZE":3,"meta":{"a":[1,{"b":null}]},"currentpage":2}""", null, 3, 2, null)]
    [InlineData("""{}""", null, 0, 0, null)]
    [InlineData("""null""", null, 0, 0, null)]
    public async Task Pagination_AnyCasing_OtherMembersSkipped_MissingMembersDefault(
        string pagination, int? totalCount, int pageSize, int currentPage, string? continuationToken)
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream(Encoding.UTF8.GetBytes("""{"pagination":""" + pagination + ""","items":""" + ItemsJson + "}")),
            s_typeInfo);

        Assert.Equal(Pagination.Create(pageSize, currentPage, continuationToken, totalCount), await sut.GetPaginationAsync());
        Assert.Equal([1, 2, 3], await ReadIdsAsync(sut));
    }

    private const string PayloadWithBlanksInStrings =
        """{"pagination":""" + PaginationJson + ""","items":[{"Id":1,"Name":"Alice Smith"},{"Id":2,"Name":"x} y  "},{"Id":3,"Name":" } \t\n "}]}""";

    public static TheoryData<int> EverySplitPointOfBlanksInStrings
    {
        get
        {
            TheoryData<int> data = [];
            for (int split = 1; split < Encoding.UTF8.GetByteCount(PayloadWithBlanksInStrings); split++)
            {
                data.Add(split);
            }

            return data;
        }
    }

    /// <summary>
    /// The closing brace the reader holds back, and the blanks after it, are data inside a string: none of them
    /// may be lost wherever a read ends.
    /// </summary>
    [Theory]
    [MemberData(nameof(EverySplitPointOfBlanksInStrings))]
    public async Task BlanksAndBracesInStrings_SurviveASplitAnywhere(int firstReadLength)
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new SplitStream(Encoding.UTF8.GetBytes(PayloadWithBlanksInStrings), firstReadLength), s_typeInfo);

        Assert.Equal(["Alice Smith", "x} y  ", " } \t\n "], await ReadNamesAsync(sut));
    }

    [Fact]
    public async Task BlanksAndBracesInStrings_SurviveReadsOfOneByte()
    {
        byte[] bytes = Encoding.UTF8.GetBytes(PayloadWithBlanksInStrings);
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut =
            JsonSerializer.DeserializeAsyncPagedEnumerable(new SplitStream(bytes, EveryOffset(bytes.Length)), s_typeInfo);

        Assert.Equal(["Alice Smith", "x} y  ", " } \t\n "], await ReadNamesAsync(sut));
    }

    /// <summary>
    /// System.Text.Json reads into what is left of its buffer, down to one byte: with a buffer of one byte every
    /// read is that small, and the held brace goes through the reader's spill.
    /// </summary>
    [Fact]
    public async Task ReadsIntoADestinationOfOneByte_KeepEveryItem()
    {
        var context = new TestItemJsonContext(new JsonSerializerOptions { DefaultBufferSize = 1 });
        var typeInfo = (JsonTypeInfo<JsonExtensionsTests.TestItem>)context.GetTypeInfo(typeof(JsonExtensionsTests.TestItem))!;
        byte[] bytes = Encoding.UTF8.GetBytes(PayloadWithBlanksInStrings);

        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut =
            JsonSerializer.DeserializeAsyncPagedEnumerable(new SplitStream(bytes, EveryOffset(bytes.Length)), typeInfo);

        Assert.Equal(["Alice Smith", "x} y  ", " } \t\n "], await ReadNamesAsync(sut));
    }

    [Theory] // comments are not part of the format: a body of comments is not read as an empty page
    [InlineData("//x")]
    [InlineData("/**/")]
    [InlineData(" /* */ ")]
    [InlineData("""{/**/"items":[]}""")]
    public async Task Comments_AreAJsonException(string body)
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream(Encoding.UTF8.GetBytes(body)), s_typeInfo);

        await Assert.ThrowsAsync<JsonException>(() => Task.Run(() => ReadIdsAsync(sut)).WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Theory] // a body without items still ends with its closing brace
    [InlineData("""{"pagination":""" + PaginationJson + "} x")]
    [InlineData("{} x")]
    [InlineData("{}}")]
    public async Task ContentAfterABodyWithoutItems_IsAJsonException(string body)
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream(Encoding.UTF8.GetBytes(body)), s_typeInfo);

        await Assert.ThrowsAsync<JsonException>(() => sut.GetPaginationAsync());
        await Assert.ThrowsAsync<JsonException>(() => ReadIdsAsync(sut));
    }

    [Fact] // a UTF-8 byte order mark is skipped, as System.Text.Json's stream readers do
    public async Task AByteOrderMark_IsSkipped()
    {
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Payload)];
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut =
            JsonSerializer.DeserializeAsyncPagedEnumerable(new SplitStream(bytes, EveryOffset(bytes.Length)), s_typeInfo);

        Assert.Equal(3, (await sut.GetPaginationAsync()).TotalCount);
        Assert.Equal([1, 2, 3], await ReadIdsAsync(sut));
    }

    [Theory] // an empty body is an empty page, not a JsonException
    [InlineData("")]
    [InlineData(" \r\n\t ")]
    public async Task EmptyBody_IsAnEmptySequence(string body)
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream(Encoding.UTF8.GetBytes(body)), s_typeInfo);

        Assert.Empty(await ReadIdsAsync(sut));
        Assert.Equal(Pagination.Empty, await sut.GetPaginationAsync());
    }

    [Theory] // a root that is not an object is not a paged body
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("\"text\"")]
    public async Task PrimitiveRoot_Throws(string body)
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream(Encoding.UTF8.GetBytes(body)), s_typeInfo);

        await Assert.ThrowsAsync<JsonException>(() => ReadIdsAsync(sut));
    }

    private static async Task<List<int>> ReadIdsAsync(IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sequence)
    {
        var ids = new List<int>();
        await foreach (JsonExtensionsTests.TestItem? item in sequence)
        {
            ids.Add(item!.Id);
        }

        return ids;
    }

    private static async Task<List<string>> ReadNamesAsync(IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sequence)
    {
        var names = new List<string>();
        await foreach (JsonExtensionsTests.TestItem? item in sequence)
        {
            names.Add(item!.Name);
        }

        return names;
    }

    private static int[] EveryOffset(int length)
    {
        int[] offsets = new int[length - 1];
        for (int i = 0; i < offsets.Length; i++)
        {
            offsets[i] = i + 1;
        }

        return offsets;
    }

    /// <summary>
    /// Returns data up to the next configured boundary on each read, then the rest once every boundary has been
    /// passed — one boundary reproduces "the first read ends here, the rest arrives afterwards"; a boundary at
    /// every offset reproduces reads of one byte.
    /// </summary>
    private sealed class SplitStream(byte[] data, params int[] readBoundaries) : Stream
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
            int end = data.Length;
            foreach (int boundary in readBoundaries)
            {
                if (_position < boundary)
                {
                    end = boundary;
                    break;
                }
            }

            int length = Math.Min(buffer.Length, end - _position);
            data.AsSpan(_position, length).CopyTo(buffer);
            _position += length;
            return length;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(Read(buffer.Span));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromResult(Read(buffer, offset, count));

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
