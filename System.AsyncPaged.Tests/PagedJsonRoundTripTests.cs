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

    private static readonly string s_kilobyte = new('x', 1_000);

    /// <summary>
    /// <see cref="Utf8JsonWriter.FlushAsync"/> over a <see cref="PipeWriter"/> only advances the pipe; data becomes
    /// readable (and reaches the network or the stream) on <see cref="PipeWriter.FlushAsync"/>. A flush that stops at
    /// the JSON writer buffers the whole response until the end.
    /// </summary>
    [Fact]
    public async Task SerializeAsyncPaged_Flushes16KBToThePipe()
    {
        var pipe = new Pipe();
        bool flushedBeforeTheEnd = false;

        IEnumerable<string> Items()
        {
            for (int i = 0; i < 40; i++)
            {
                if (i == 20)
                {
                    // About 20 KB written: 16 KB were flushed before item 21 is requested.
                    flushedBeforeTheEnd = pipe.Reader.TryRead(out ReadResult read);
                    if (flushedBeforeTheEnd)
                    {
                        pipe.Reader.AdvanceTo(read.Buffer.Start);
                    }
                }

                yield return s_kilobyte;
            }
        }

        await JsonSerializer.SerializeAsyncPaged(pipe.Writer, Items().ToAsyncEnumerable().ToAsyncPagedEnumerable(Pagination.Empty),
            PagedIntContext.Default.String);

        Assert.True(flushedBeforeTheEnd);
    }

    [Fact] // a source that waits: the items written so far are flushed first, whatever their size
    public async Task SerializeAsyncPaged_FlushesBeforeWaitingForTheSource()
    {
        var pipe = new Pipe();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async IAsyncEnumerable<int> Items()
        {
            yield return 1;
            await gate.Task.ConfigureAwait(false);
            yield return 2;
        }

        Task serialization = JsonSerializer.SerializeAsyncPaged(pipe.Writer, Items().ToAsyncPagedEnumerable(Pagination.Empty),
            PagedIntContext.Default.Int32);

        ReadResult read = await pipe.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        string written = Encoding.UTF8.GetString(read.Buffer);
        pipe.Reader.AdvanceTo(read.Buffer.Start, read.Buffer.End);

        Assert.EndsWith("\"items\":[1", written, StringComparison.Ordinal);
        Assert.False(serialization.IsCompleted);

        gate.SetResult();
        await serialization;
    }

    /// <summary>
    /// A flush's <see cref="FlushResult"/> tells the writer whether the reader on the other end of the pipe is still
    /// there. When the reader completes mid-stream (a client that disconnects), serialization must stop feeding the
    /// dead pipe instead of enumerating the whole source and completing normally rather than throwing.
    /// </summary>
    [Fact]
    public async Task SerializeAsyncPaged_WhenReaderCompletesMidStream_StopsEnumeratingWithoutThrowing()
    {
        var pipe = new Pipe();
        int moveNextCalls = 0;

        IEnumerable<string> Items()
        {
            for (int i = 0; i < 2_001; i++)
            {
                moveNextCalls++;

                if (i == 20)
                {
                    // About 20 KB written: the first 16 KB were flushed. Read them, then abandon the pipe exactly like
                    // a client that disconnects mid-stream.
                    if (pipe.Reader.TryRead(out ReadResult read))
                    {
                        pipe.Reader.AdvanceTo(read.Buffer.End);
                    }

                    pipe.Reader.Complete();
                }

                yield return s_kilobyte;
            }
        }

        await JsonSerializer.SerializeAsyncPaged(pipe.Writer, Items().ToAsyncEnumerable().ToAsyncPagedEnumerable(Pagination.Empty),
            PagedIntContext.Default.String);

        // The next flush (about 32 KB) sees the completed reader and stops: nowhere near all 2,001 items.
        Assert.InRange(moveNextCalls, 21, 40);
    }

    [Fact] // the reader leaves while the source waits: the move in progress ends, then the serialization stops quietly
    public async Task SerializeAsyncPaged_WhenReaderLeavesWhileTheSourceWaits_EndsTheMoveAndStops()
    {
        var pipe = new Pipe();
        var flushed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int produced = 0;

        async IAsyncEnumerable<int> Items()
        {
            produced++;
            yield return 1;
            await pipe.Reader.CompleteAsync().ConfigureAwait(false);

            // The source waits until the serializer has flushed: the move is in progress during the flush.
            await flushed.Task.ConfigureAwait(false);
            produced++;
            yield return 2;
            produced++;
            yield return 3;
        }

        await JsonSerializer.SerializeAsyncPaged(new SignalingPipeWriter(pipe.Writer, flushed),
            Items().ToAsyncPagedEnumerable(Pagination.Empty), PagedIntContext.Default.Int32);

        Assert.Equal(2, produced);
    }

    [Fact] // a source that fails while it waits, after the flush: its failure is the serialization's
    public async Task SerializeAsyncPaged_ASourceFailingAfterTheFlush_Throws()
    {
        var pipe = new Pipe();
        var flushed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async IAsyncEnumerable<int> Items()
        {
            yield return 1;
            await flushed.Task.ConfigureAwait(false);
            throw new InvalidOperationException("source");
        }

        InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            JsonSerializer.SerializeAsyncPaged(new SignalingPipeWriter(pipe.Writer, flushed),
                Items().ToAsyncPagedEnumerable(Pagination.Empty), PagedIntContext.Default.Int32));

        Assert.Equal("source", failure.Message);
    }

    [Theory] // the flush fails while the source waits: the move ends before the source is disposed, the flush's failure is reported
    [InlineData(false)]
    [InlineData(true)]
    public async Task SerializeAsyncPaged_AFlushFailingWhileTheSourceWaits_EndsTheMoveThenThrows(bool cancellation)
    {
        var pipe = new Pipe();
        var flushed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception thrown = cancellation ? new OperationCanceledException() : new IOException("flush");
        bool moveEnded = false;
        bool disposedAfterTheMove = false;

        async IAsyncEnumerable<int> Items()
        {
            try
            {
                yield return 1;
                await flushed.Task.ConfigureAwait(false);
                moveEnded = true;
                yield return 2;
            }
            finally
            {
                disposedAfterTheMove = moveEnded;
            }
        }

        Exception failure = await Assert.ThrowsAnyAsync<Exception>(() =>
            JsonSerializer.SerializeAsyncPaged(new SignalingPipeWriter(pipe.Writer, flushed, thrown),
                Items().ToAsyncPagedEnumerable(Pagination.Empty), PagedIntContext.Default.Int32));

        Assert.Same(thrown, failure);
        Assert.True(disposedAfterTheMove);
    }

    /// <summary>A pipe writer that signals each flush once the inner writer has flushed, or fails it with
    /// <paramref name="failure"/> after the signal.</summary>
    private sealed class SignalingPipeWriter(PipeWriter inner, TaskCompletionSource flushed, Exception? failure = null) : PipeWriter
    {
        public override void Advance(int bytes) => inner.Advance(bytes);

        public override void CancelPendingFlush() => inner.CancelPendingFlush();

        public override void Complete(Exception? exception = null) => inner.Complete(exception);

        public override async ValueTask<FlushResult> FlushAsync(CancellationToken cancellationToken = default)
        {
            if (failure is not null)
            {
                flushed.TrySetResult();
                throw failure;
            }

            FlushResult result = await inner.FlushAsync(cancellationToken).ConfigureAwait(false);
            flushed.TrySetResult();
            return result;
        }

        public override Memory<byte> GetMemory(int sizeHint = 0) => inner.GetMemory(sizeHint);

        public override Span<byte> GetSpan(int sizeHint = 0) => inner.GetSpan(sizeHint);
    }
}

[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(string))]
internal sealed partial class PagedIntContext : JsonSerializerContext;
