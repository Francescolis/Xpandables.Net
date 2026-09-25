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

    /// <summary>Returns the first <c>firstReadLength</c> bytes on its first read and the rest afterwards.</summary>
    private sealed class SplitStream(byte[] data, int firstReadLength) : Stream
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
            int end = _position < firstReadLength ? firstReadLength : data.Length;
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
