using System.Collections.Generic;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace System.AsyncPaged.Tests;

/// <summary>
/// The paged reader must not depend on how the transport chops the body. It used to: the items
/// array is entered through its property name, so a read that ended inside the array resumed with
/// no way back into it, and every element after the split was walked over and dropped — silently,
/// with pagination still reporting the full count. Over HTTP that made a list lose its tail
/// whenever the response spanned more than one read.
/// </summary>
public sealed class JsonPagedChunkedReadTests
{
    private static readonly JsonTypeInfo<JsonExtensionsTests.TestItem> s_typeInfo =
        (JsonTypeInfo<JsonExtensionsTests.TestItem>)TestItemJsonContext.Default
            .GetTypeInfo(typeof(JsonExtensionsTests.TestItem))!;

    private const string Payload =
        """{"pagination":{"TotalCount":3,"PageSize":3,"CurrentPage":1,"ContinuationToken":null,"IsUnknown":false,"Skip":0,"Take":3,"HasContinuation":false,"IsFirstPage":true,"IsLastPage":true,"HasPreviousPage":false,"HasNextPage":false,"IsPaginated":true,"TotalPages":1},"items":[{"Id":1,"Name":"Alice"},{"Id":2,"Name":"Bob"},{"Id":3,"Name":"Carol"}]}""";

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

        var items = new List<JsonExtensionsTests.TestItem?>();
        await foreach (JsonExtensionsTests.TestItem? item in deserialized)
        {
            items.Add(item);
        }

        await writer;

        Assert.Equal(3, items.Count);
        Assert.Equal([1, 2, 3], items.ConvertAll(item => item!.Id));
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

    /// <summary>
    /// A split inside the pagination object used to lose it: the property name was committed before its value
    /// was complete, so the next read resumed inside the object and never saw the name again. Requested first,
    /// the pagination scan then walked over the whole items array as well.
    /// </summary>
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

        var items = new List<JsonExtensionsTests.TestItem?>();
        await foreach (JsonExtensionsTests.TestItem? item in sut)
        {
            items.Add(item);
        }

        if (!paginationFirst)
        {
            pagination = await sut.GetPaginationAsync();
        }

        Assert.Equal(3, pagination.TotalCount);
        Assert.Equal(3, pagination.PageSize);
        Assert.Equal([1, 2, 3], items.ConvertAll(item => item!.Id));
    }

    private const string PayloadWithUnknownNestedItemsProperty =
        """{"pagination":{"TotalCount":3,"PageSize":3,"CurrentPage":1,"ContinuationToken":null,"IsUnknown":false,"Skip":0,"Take":3,"HasContinuation":false,"IsFirstPage":true,"IsLastPage":true,"HasPreviousPage":false,"HasNextPage":false,"IsPaginated":true,"TotalPages":1},"meta":{"items":[{"Id":99,"Name":"Ghost"}]},"items":[{"Id":1,"Name":"Alice"},{"Id":2,"Name":"Bob"},{"Id":3,"Name":"Carol"}]}""";

    public static TheoryData<int> EverySplitPointForUnknownNestedItemsProperty
    {
        get
        {
            TheoryData<int> data = [];

            for (int split = 1; split < Encoding.UTF8.GetByteCount(PayloadWithUnknownNestedItemsProperty); split++)
            {
                data.Add(split);
            }

            return data;
        }
    }

    /// <summary>
    /// A split inside an unknown property's value used to lose the same way the pagination value did (Task 3):
    /// a failed <c>TrySkip</c> committed past the property name, so the next read resumed inside the skipped
    /// value and treated its own nested property names — such as a nested "items" — as top-level. Here the
    /// unknown "meta" property carries a nested "items" array that must never be mistaken for the real one.
    /// </summary>
    [Theory]
    [MemberData(nameof(EverySplitPointForUnknownNestedItemsProperty))]
    public async Task Pagination_and_items_survive_a_split_inside_an_unknown_property_with_a_nested_items_array(
        int firstReadLength)
    {
        PipeReader reader = PipeReader.Create(
            new SplitStream(Encoding.UTF8.GetBytes(PayloadWithUnknownNestedItemsProperty), firstReadLength));
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut =
            JsonSerializer.DeserializeAsyncPagedEnumerable(reader, s_typeInfo);

        var items = new List<JsonExtensionsTests.TestItem?>();
        await foreach (JsonExtensionsTests.TestItem? item in sut)
        {
            items.Add(item);
        }

        Pagination pagination = await sut.GetPaginationAsync();

        Assert.Equal(3, pagination.TotalCount);
        Assert.Equal([1, 2, 3], items.ConvertAll(item => item!.Id));
    }

    private const string PayloadWithPaginationLast =
        """{"items":[{"Id":1,"Name":"Alice"},{"Id":2,"Name":"Bob"},{"Id":3,"Name":"Carol"}],"pagination":{"TotalCount":3,"PageSize":3,"CurrentPage":1,"ContinuationToken":null,"IsUnknown":false,"Skip":0,"Take":3,"HasContinuation":false,"IsFirstPage":true,"IsLastPage":true,"HasPreviousPage":false,"HasNextPage":false,"IsPaginated":true,"TotalPages":1}}""";

    public static TheoryData<int> EverySplitPointForPaginationLast
    {
        get
        {
            TheoryData<int> data = [];

            for (int split = 1; split < Encoding.UTF8.GetByteCount(PayloadWithPaginationLast); split++)
            {
                data.Add(split);
            }

            return data;
        }
    }

    /// <summary>
    /// Mirrors <see cref="Pagination_and_items_survive_a_split_anywhere_in_the_body"/> for a payload that puts
    /// "pagination" after "items". Only items-first enumeration is supported in that order: pagination is not
    /// on the wire yet when items starts, so it can only be read once the items have gone by.
    /// </summary>
    [Theory]
    [MemberData(nameof(EverySplitPointForPaginationLast))]
    public async Task Items_and_pagination_survive_a_split_anywhere_in_the_body_when_pagination_is_last(
        int firstReadLength)
    {
        PipeReader reader = PipeReader.Create(
            new SplitStream(Encoding.UTF8.GetBytes(PayloadWithPaginationLast), firstReadLength));
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut =
            JsonSerializer.DeserializeAsyncPagedEnumerable(reader, s_typeInfo);

        var items = new List<JsonExtensionsTests.TestItem?>();
        await foreach (JsonExtensionsTests.TestItem? item in sut)
        {
            items.Add(item);
        }

        Pagination pagination = await sut.GetPaginationAsync();

        Assert.Equal([1, 2, 3], items.ConvertAll(item => item!.Id));
        Assert.Equal(3, pagination.TotalCount);
        Assert.Equal(3, pagination.PageSize);
    }

    private const string NonArrayItemsValueMarker = "\"items\":{\"items\":[99]}";

    private const string PayloadWithNonArrayItemsValue =
        """{"pagination":{"TotalCount":3,"PageSize":3,"CurrentPage":1,"ContinuationToken":null,"IsUnknown":false,"Skip":0,"Take":3,"HasContinuation":false,"IsFirstPage":true,"IsLastPage":true,"HasPreviousPage":false,"HasNextPage":false,"IsPaginated":true,"TotalPages":1},"items":{"items":[99]},"items":[{"Id":1,"Name":"Alice"},{"Id":2,"Name":"Bob"},{"Id":3,"Name":"Carol"}]}""";

    public static TheoryData<int> EverySplitPointForNonArrayItemsValue
    {
        get
        {
            TheoryData<int> data = [];

            for (int split = 1; split < Encoding.UTF8.GetByteCount(PayloadWithNonArrayItemsValue); split++)
            {
                data.Add(split);
            }

            return data;
        }
    }

    /// <summary>
    /// Pins the rewind for the first "items" property here — its value is not an array, so the reader falls
    /// into the same failed-<c>TrySkip</c>-then-rewind branch as an unknown property, in the same read that
    /// consumed the property name and the value's opening token. A second, real "items" array follows, and the
    /// ghost item nested inside the first (skipped) value must never reach the output.
    /// </summary>
    [Theory]
    [MemberData(nameof(EverySplitPointForNonArrayItemsValue))]
    public async Task Pagination_and_items_survive_a_split_inside_a_non_array_items_value(int firstReadLength)
    {
        PipeReader reader = PipeReader.Create(
            new SplitStream(Encoding.UTF8.GetBytes(PayloadWithNonArrayItemsValue), firstReadLength));
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut =
            JsonSerializer.DeserializeAsyncPagedEnumerable(reader, s_typeInfo);

        var items = new List<JsonExtensionsTests.TestItem?>();
        await foreach (JsonExtensionsTests.TestItem? item in sut)
        {
            items.Add(item);
        }

        Pagination pagination = await sut.GetPaginationAsync();

        Assert.Equal(3, pagination.TotalCount);
        Assert.Equal([1, 2, 3], items.ConvertAll(item => item!.Id));
    }

    public static TheoryData<int> SecondSplitPointsInsideTheNonArrayItemsValue
    {
        get
        {
            int markerStart = PayloadWithNonArrayItemsValue.IndexOf(NonArrayItemsValueMarker, StringComparison.Ordinal);
            int firstBoundary = markerStart + "\"items\":".Length;
            int valueEnd = markerStart + NonArrayItemsValueMarker.Length;

            TheoryData<int> data = [];

            // Exhaustive for the value itself: the first boundary is pinned right after the property name
            // (so the resume goes through the awaitingItemsArray path, not the same-read TrySkip path above),
            // and the second boundary sweeps every offset strictly inside the value that follows it.
            for (int secondBoundary = firstBoundary + 1; secondBoundary < valueEnd; secondBoundary++)
            {
                data.Add(secondBoundary);
            }

            return data;
        }
    }

    /// <summary>
    /// A split placed exactly after the "items" property name (before its value's opening token has arrived)
    /// sets <c>awaitingItemsArray</c> and resumes on the next read. When that next read's own token — the
    /// value's opening <c>{</c> — is followed by a second split inside the value, the resumed <c>TrySkip</c>
    /// used to fail without rewinding, committing past the opening token and exposing the value's own nested
    /// property names (a nested "items" here) as if they were top-level.
    /// </summary>
    [Theory]
    [MemberData(nameof(SecondSplitPointsInsideTheNonArrayItemsValue))]
    public async Task Pagination_and_items_survive_a_two_way_split_inside_the_awaited_items_value(int secondBoundary)
    {
        int markerStart = PayloadWithNonArrayItemsValue.IndexOf(NonArrayItemsValueMarker, StringComparison.Ordinal);
        int firstBoundary = markerStart + "\"items\":".Length;

        PipeReader reader = PipeReader.Create(
            new SplitStream(Encoding.UTF8.GetBytes(PayloadWithNonArrayItemsValue), firstBoundary, secondBoundary));
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut =
            JsonSerializer.DeserializeAsyncPagedEnumerable(reader, s_typeInfo);

        var items = new List<JsonExtensionsTests.TestItem?>();
        await foreach (JsonExtensionsTests.TestItem? item in sut)
        {
            items.Add(item);
        }

        Pagination pagination = await sut.GetPaginationAsync();

        Assert.Equal(3, pagination.TotalCount);
        Assert.Equal([1, 2, 3], items.ConvertAll(item => item!.Id));
    }

    private const string PayloadWithNestedPaginationBeforeTheRealOne =
        """{"meta":{"pagination":{"TotalCount":999,"PageSize":999,"CurrentPage":999,"ContinuationToken":null,"IsUnknown":false,"Skip":0,"Take":999,"HasContinuation":false,"IsFirstPage":true,"IsLastPage":true,"HasPreviousPage":false,"HasNextPage":false,"IsPaginated":true,"TotalPages":1}},"pagination":{"TotalCount":3,"PageSize":3,"CurrentPage":1,"ContinuationToken":null,"IsUnknown":false,"Skip":0,"Take":3,"HasContinuation":false,"IsFirstPage":true,"IsLastPage":true,"HasPreviousPage":false,"HasNextPage":false,"IsPaginated":true,"TotalPages":1},"items":[{"Id":1,"Name":"Alice"},{"Id":2,"Name":"Bob"},{"Id":3,"Name":"Carol"}]}""";

    private const string PaginationJson =
        """{"TotalCount":3,"PageSize":3,"CurrentPage":1,"ContinuationToken":null,"IsUnknown":false,"Skip":0,"Take":3,"HasContinuation":false,"IsFirstPage":true,"IsLastPage":true,"HasPreviousPage":false,"HasNextPage":false,"IsPaginated":true,"TotalPages":1}""";

    private const string ItemsFirstPayload =
        """{"items":[{"Id":1,"Name":"Alice"},{"Id":2,"Name":"Bob"},{"Id":3,"Name":"Carol"}],"pagination":""" + PaginationJson + "}";

    [Fact] // R2 F1 scenario A: the pagination scan used to walk over the items and drop them
    public async Task ItemsFirst_PaginationRequestedFirst_KeepsEveryItem()
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream(Encoding.UTF8.GetBytes(ItemsFirstPayload)), s_typeInfo);

        Pagination pagination = await sut.GetPaginationAsync();
        var items = new List<JsonExtensionsTests.TestItem?>();
        await foreach (JsonExtensionsTests.TestItem? item in sut)
        {
            items.Add(item);
        }

        Assert.Equal(3, pagination.TotalCount);
        Assert.Equal([1, 2, 3], items.ConvertAll(item => item!.Id));
    }

    public static TheoryData<int> EverySplitPointForItemsFirst
    {
        get
        {
            TheoryData<int> data = [];
            for (int split = 1; split < Encoding.UTF8.GetByteCount(ItemsFirstPayload); split++)
            {
                data.Add(split);
            }

            return data;
        }
    }

    [Theory] // R2 F1 scenario B: pagination requested after the first item, wherever the body is split
    [MemberData(nameof(EverySplitPointForItemsFirst))]
    public async Task PaginationRequestedMidEnumeration_KeepsEveryItem(int firstReadLength)
    {
        PipeReader reader = PipeReader.Create(new SplitStream(Encoding.UTF8.GetBytes(ItemsFirstPayload), firstReadLength));
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(reader, s_typeInfo);

        var items = new List<JsonExtensionsTests.TestItem?>();
        Pagination pagination;
        await using (IAsyncPagedEnumerator<JsonExtensionsTests.TestItem?> enumerator = sut.GetAsyncEnumerator())
        {
            Assert.True(await enumerator.MoveNextAsync());
            items.Add(enumerator.Current);
            pagination = await sut.GetPaginationAsync();
            while (await enumerator.MoveNextAsync())
            {
                items.Add(enumerator.Current);
            }
        }

        Assert.Equal(3, pagination.TotalCount);
        Assert.Equal([1, 2, 3], items.ConvertAll(item => item!.Id));
    }

    [Fact] // R2 owner: a root array is not a paged body unless topLevelValues is set
    public async Task RootArray_WithoutTopLevelValues_Throws()
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream("""[{"Id":1,"Name":"Alice"}]"""u8.ToArray()), s_typeInfo);

        JsonException exception = await Assert.ThrowsAsync<JsonException>(async () =>
        {
            await foreach (JsonExtensionsTests.TestItem? _ in sut)
            {
            }
        });

        Assert.Contains("\"items\"", exception.Message, StringComparison.Ordinal);
    }

    private const string MalformedItemPayload =
        """{"items":[{"Id":1,"Name":"Alice"},{"Id":"x","Name":"Bob"}],"pagination":""" + PaginationJson + "}";

    [Fact] // R2 final review 2: a parse failure is recorded; the next consumer reports it, not an InvalidOperationException
    public async Task MalformedItem_PaginationFirst_ThenItems_BothReportTheJsonException()
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream(Encoding.UTF8.GetBytes(MalformedItemPayload)), s_typeInfo);

        await Assert.ThrowsAsync<JsonException>(() => sut.GetPaginationAsync());
        await Assert.ThrowsAsync<JsonException>(async () =>
        {
            await foreach (JsonExtensionsTests.TestItem? _ in sut)
            {
            }
        });
    }

    [Fact] // R2 final review 2: the iterator's failure is not turned into an empty pagination
    public async Task MalformedItem_ItemsFirst_ThenPagination_BothReportTheJsonException()
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream(Encoding.UTF8.GetBytes(MalformedItemPayload)), s_typeInfo);

        await Assert.ThrowsAsync<JsonException>(async () =>
        {
            await foreach (JsonExtensionsTests.TestItem? _ in sut)
            {
            }
        });
        await Assert.ThrowsAsync<JsonException>(() => sut.GetPaginationAsync());
    }

    [Fact] // R2 final review 4: an empty body is an empty page, not a JsonException
    public async Task EmptyBody_IsAnEmptySequence()
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream([]), s_typeInfo);

        var items = new List<JsonExtensionsTests.TestItem?>();
        await foreach (JsonExtensionsTests.TestItem? item in sut)
        {
            items.Add(item);
        }

        Assert.Empty(items);
        Assert.Equal(Pagination.Empty, await sut.GetPaginationAsync());
    }

    [Theory] // R2 final review: a root that is not an object is not a paged body
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("\"text\"")]
    public async Task PrimitiveRoot_Throws(string body)
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream(Encoding.UTF8.GetBytes(body)), s_typeInfo);

        await Assert.ThrowsAsync<JsonException>(async () =>
        {
            await foreach (JsonExtensionsTests.TestItem? _ in sut)
            {
            }
        });
    }

    /// <summary>
    /// The pagination factory used to scan for a "pagination" property name at any depth, so a "meta" object
    /// preceding the real one — carrying its own nested "pagination" for whatever reason — was matched first
    /// when the pagination was requested before enumeration. It must only match the top-level property
    /// (<c>Utf8JsonReader.CurrentDepth == 1</c> when the name is read).
    /// </summary>
    [Fact]
    public async Task GetPaginationAsync_RequestedFirst_IgnoresANestedPaginationProperty()
    {
        var pipe = new Pipe();
        await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(PayloadWithNestedPaginationBeforeTheRealOne));
        await pipe.Writer.CompleteAsync();

        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut =
            JsonSerializer.DeserializeAsyncPagedEnumerable(pipe.Reader, s_typeInfo);

        Pagination pagination = await sut.GetPaginationAsync();

        Assert.Equal(3, pagination.TotalCount);
        Assert.Equal(3, pagination.PageSize);
        Assert.Equal(1, pagination.CurrentPage);
    }

    /// <summary>
    /// Returns data up to the next configured boundary on each read, then the rest once every boundary has been
    /// passed — one boundary reproduces "the first read ends here, the rest arrives afterwards"; several
    /// reproduce a value split by more than one read boundary (e.g. once right after a property name, and again
    /// partway through its value).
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
