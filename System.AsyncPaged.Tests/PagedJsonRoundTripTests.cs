/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Covers reading the paged wire format when pagination and items are consumed together.
/// </summary>
/// <remarks>
/// The items iterator and the pagination factory used to drive the same <see cref="PipeReader"/> independently,
/// each with its own <see cref="Utf8JsonReader"/> state and its own <c>ReadAsync</c>/<c>AdvanceTo</c> pair. A pipe
/// has one read position, so interleaving them corrupted the parse — and interleaving is the normal case, because
/// both the serializer and <c>AsyncPagedResult</c> ask for pagination while streaming.
/// </remarks>
public sealed class PagedJsonRoundTripTests
{
    private const string Payload =
        """{"pagination":{"totalCount":3,"pageSize":3,"currentPage":1,"continuationToken":null},"items":[1,2,3]}""";

    private static PipeReader ReaderOver(string json) =>
        PipeReader.Create(new MemoryStream(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public async Task PaginationBeforeEnumeration_ThenItemsStillParse()
    {
        IAsyncPagedEnumerable<int> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            ReaderOver(Payload), PagedIntContext.Default.Int32);

        Pagination pagination = await sut.GetPaginationAsync();

        Assert.Equal(3, pagination.TotalCount);

        List<int> items = [];
        await foreach (int item in sut)
        {
            items.Add(item);
        }

        Assert.Equal([1, 2, 3], items);
    }

    [Fact]
    public async Task PaginationDuringEnumeration_DoesNotCorruptTheStream()
    {
        IAsyncPagedEnumerable<int> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            ReaderOver(Payload), PagedIntContext.Default.Int32);

        List<int> items = [];
        Pagination? observed = null;

        await foreach (int item in sut)
        {
            items.Add(item);

            // Requesting pagination mid-enumeration is exactly what the serializer does.
            observed ??= await sut.GetPaginationAsync();
        }

        Assert.Equal([1, 2, 3], items);
        Assert.Equal(3, observed!.Value.TotalCount);
    }

    [Fact]
    public async Task EnumerationOnly_ParsesAllItems()
    {
        IAsyncPagedEnumerable<int> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            ReaderOver(Payload), PagedIntContext.Default.Int32);

        List<int> items = [];
        await foreach (int item in sut)
        {
            items.Add(item);
        }

        Assert.Equal([1, 2, 3], items);
    }

    [Fact]
    public async Task PaginationRequestedTwice_IsServedFromCache()
    {
        IAsyncPagedEnumerable<int> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            ReaderOver(Payload), PagedIntContext.Default.Int32);

        Pagination first = await sut.GetPaginationAsync();
        Pagination second = await sut.GetPaginationAsync();

        Assert.Equal(first.TotalCount, second.TotalCount);

        List<int> items = [];
        await foreach (int item in sut)
        {
            items.Add(item);
        }

        Assert.Equal([1, 2, 3], items);
    }

    [Fact]
    public async Task SerializeThenDeserialize_RoundTrips()
    {
        var pipe = new Pipe();

        IAsyncPagedEnumerable<int> source = AsyncPagedEnumerable.Create(
            new[] { 7, 8, 9 }.ToAsyncEnumerable(),
            _ => ValueTask.FromResult(Pagination.FromTotalCount(3)));

        await JsonSerializer.SerializeAsyncPaged(pipe.Writer, source, PagedIntContext.Default.Int32);
        await pipe.Writer.CompleteAsync();

        IAsyncPagedEnumerable<int> round = JsonSerializer.DeserializeAsyncPagedEnumerable(
            pipe.Reader, PagedIntContext.Default.Int32);

        Pagination pagination = await round.GetPaginationAsync();
        Assert.Equal(3, pagination.TotalCount);

        List<int> items = [];
        await foreach (int item in round)
        {
            items.Add(item);
        }

        Assert.Equal([7, 8, 9], items);
    }

    /// <summary>
    /// <see cref="Utf8JsonWriter.FlushAsync"/> over a <see cref="PipeWriter"/> only advances the pipe; data becomes
    /// readable (and reaches the network or the stream) on <see cref="PipeWriter.FlushAsync"/>. A batch flush that
    /// stops at the JSON writer buffers the whole response until the end.
    /// </summary>
    [Fact]
    public async Task SerializeAsyncPaged_FlushesEachBatchToThePipe()
    {
        var pipe = new Pipe();
        bool firstBatchReadable = false;

        IEnumerable<int> Items()
        {
            for (int i = 0; i < 201; i++)
            {
                if (i == 200)
                {
                    // 201 items make batches of 200 (FlushStrategy): the first batch was flushed before
                    // item 201 is requested.
                    firstBatchReadable = pipe.Reader.TryRead(out ReadResult read);
                    if (firstBatchReadable)
                    {
                        pipe.Reader.AdvanceTo(read.Buffer.Start);
                    }
                }

                yield return i;
            }
        }

        IAsyncPagedEnumerable<int> source = AsyncPagedEnumerable.Create(
            Items().ToAsyncEnumerable(),
            _ => ValueTask.FromResult(Pagination.FromTotalCount(201)));

        await JsonSerializer.SerializeAsyncPaged(pipe.Writer, source, PagedIntContext.Default.Int32);

        Assert.True(firstBatchReadable);
    }

    /// <summary>
    /// A batch flush's <see cref="FlushResult"/> tells the writer whether the reader on the other end of the pipe
    /// is still there. When the reader completes mid-stream (a client that disconnects), serialization must stop
    /// feeding the dead pipe instead of enumerating the whole source and completing normally rather than throwing.
    /// </summary>
    [Fact]
    public async Task SerializeAsyncPaged_WhenReaderCompletesMidStream_StopsEnumeratingWithoutThrowing()
    {
        var pipe = new Pipe();
        int moveNextCalls = 0;

        IEnumerable<int> Items()
        {
            for (int i = 0; i < 2_001; i++)
            {
                moveNextCalls++;

                if (i == 200)
                {
                    // Pagination.TotalCount below (999) makes batches of 200 (FlushStrategy): the first batch was
                    // flushed before item 201 is requested. Read it, then abandon the pipe exactly like a client
                    // that disconnects mid-stream.
                    if (pipe.Reader.TryRead(out ReadResult read))
                    {
                        pipe.Reader.AdvanceTo(read.Buffer.End);
                    }

                    pipe.Reader.Complete();
                }

                yield return i;
            }
        }

        IAsyncPagedEnumerable<int> source = AsyncPagedEnumerable.Create(
            Items().ToAsyncEnumerable(),
            _ => ValueTask.FromResult(Pagination.FromTotalCount(999)));

        await JsonSerializer.SerializeAsyncPaged(pipe.Writer, source, PagedIntContext.Default.Int32);

        // The next batch boundary (item 400) sees the completed reader and stops: nowhere near all 2,001 items.
        Assert.True(moveNextCalls < 2_001);
    }
}

[JsonSerializable(typeof(int))]
internal sealed partial class PagedIntContext : JsonSerializerContext;
