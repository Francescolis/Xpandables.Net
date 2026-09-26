
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipelines;
using System.Linq;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace System.AsyncPaged.Tests;
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(JsonExtensionsTests.TestItem))]
[JsonSerializable(typeof(JsonExtensionsTests.TestItem[]))]
[JsonSerializable(typeof(int))]
internal partial class TestItemJsonContext : JsonSerializerContext
{
}

internal static class BufferHelper
{
    public static byte[] ToByteArray(this ReadOnlySequence<byte> sequence)
    {
        if (sequence.IsSingleSegment)
        {
            return sequence.First.Span.ToArray();
        }

        var ms = new MemoryStream((int)sequence.Length);
        foreach (ReadOnlyMemory<byte> segment in sequence)
        {
            ms.Write(segment.Span);
        }
        return ms.ToArray();
    }
}

public sealed class JsonExtensionsTests
{
    internal sealed record TestItem(int Id, string Name);

    private static readonly JsonTypeInfo<TestItem> s_jsonTypeInfo =
        new TestItemJsonContext().TestItem;

    private static IAsyncPagedEnumerable<TestItem> CreateTestPagedEnumerable()
    {
		TestItem[] items = new[]
        {
            new TestItem(1, "Alice"),
            new TestItem(2, "Bob"),
            new TestItem(3, "Charlie"),
        };

        return AsyncPagedEnumerable.Create(
            items.ToAsyncEnumerable(),
            _ => ValueTask.FromResult(Pagination.Create(10, 1, totalCount: 3)),
            PaginationStrategy.Manual);
    }

    [Fact]
    public async Task SerializeAsyncPaged_ToPipeWriter_WritesJson()
    {
        var pipe = new Pipe();
        IAsyncPagedEnumerable<TestItem> paged = CreateTestPagedEnumerable();

        await JsonSerializer.SerializeAsyncPaged(
            pipe.Writer, paged, s_jsonTypeInfo);

        pipe.Writer.Complete();
        ReadResult result = await pipe.Reader.ReadAsync();

        byte[] bytes = result.Buffer.ToByteArray();
        string json = Encoding.UTF8.GetString(bytes);
        Assert.Contains("\"pagination\"", json);
        Assert.Contains("\"items\"", json);
        Assert.Contains("\"Id\"", json);
        Assert.Contains("\"Name\"", json);
        Assert.Contains("Alice", json);
        Assert.Contains("Bob", json);
        Assert.Contains("Charlie", json);

        pipe.Reader.Complete();
    }

    [Fact]
    public async Task SerializeAsyncPaged_ToStream_WritesJson()
    {
        using var stream = new MemoryStream();
        IAsyncPagedEnumerable<TestItem> paged = CreateTestPagedEnumerable();

        await JsonSerializer.SerializeAsyncPaged(
            stream, paged, s_jsonTypeInfo);

        stream.Position = 0;
        using var reader = new StreamReader(stream);
        string json = await reader.ReadToEndAsync();

        Assert.Contains("\"pagination\"", json);
        Assert.Contains("\"items\"", json);
    }

    [Fact]
    public async Task SerializeAsyncPaged_WithJsonSerializerContext()
    {
        var pipe = new Pipe();
        IAsyncPagedEnumerable<TestItem> paged = CreateTestPagedEnumerable();
        var context = new TestItemJsonContext();

        await JsonSerializer.SerializeAsyncPaged(
            pipe.Writer, paged, context);

        pipe.Writer.Complete();
        ReadResult result = await pipe.Reader.ReadAsync();

        byte[] bytes = result.Buffer.ToByteArray();
        string json = Encoding.UTF8.GetString(bytes);
        Assert.Contains("\"pagination\"", json);
        Assert.Contains("\"items\"", json);

        pipe.Reader.Complete();
    }

    [Fact]
    public async Task SerializeAsyncPaged_ToStream_WithJsonSerializerContext()
    {
        using var stream = new MemoryStream();
        IAsyncPagedEnumerable<TestItem> paged = CreateTestPagedEnumerable();
        var context = new TestItemJsonContext();

        await JsonSerializer.SerializeAsyncPaged(
            stream, paged, context);

        stream.Position = 0;
        using var reader = new StreamReader(stream);
        string json = await reader.ReadToEndAsync();

        Assert.Contains("\"pagination\"", json);
        Assert.Contains("\"items\"", json);
    }

    [Fact]
    public async Task SerializeAsyncPaged_NullPipeWriter_ThrowsArgumentNull()
    {
        PipeWriter writer = null!;
        IAsyncPagedEnumerable<TestItem> paged = CreateTestPagedEnumerable();
        await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await JsonSerializer.SerializeAsyncPaged(writer, paged, s_jsonTypeInfo));
    }

    [Fact]
    public async Task SerializeAsyncPaged_NullPagedEnumerable_ThrowsArgumentNull()
    {
        var pipe = new Pipe();
        IAsyncPagedEnumerable<TestItem> paged = null!;
        await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await JsonSerializer.SerializeAsyncPaged(pipe.Writer, paged, s_jsonTypeInfo));
    }

    [Fact]
    public async Task SerializeAsyncPaged_NullJsonTypeInfo_ThrowsArgumentNull()
    {
        var pipe = new Pipe();
        IAsyncPagedEnumerable<TestItem> paged = CreateTestPagedEnumerable();
        JsonTypeInfo<TestItem> typeInfo = null!;
        await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await JsonSerializer.SerializeAsyncPaged(pipe.Writer, paged, typeInfo));
    }

    [Fact]
    public async Task SerializeAsyncPaged_NullContext_ThrowsArgumentNull()
    {
        var pipe = new Pipe();
        IAsyncPagedEnumerable<TestItem> paged = CreateTestPagedEnumerable();
        JsonSerializerContext context = null!;
        await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await JsonSerializer.SerializeAsyncPaged(pipe.Writer, paged, context));
    }

    [Fact]
    public async Task DeserializeAsyncPagedEnumerable_FromStream_ReadsItems()
    {
        var pipe = new Pipe();
        IAsyncPagedEnumerable<TestItem> paged = CreateTestPagedEnumerable();

        await JsonSerializer.SerializeAsyncPaged(
            pipe.Writer, paged, s_jsonTypeInfo);
        pipe.Writer.Complete();

        ReadResult readResult = await pipe.Reader.ReadAsync();
        byte[] readBuffer = readResult.Buffer.ToByteArray();
        using var stream = new MemoryStream(readBuffer);
        pipe.Reader.Complete();

        IAsyncPagedEnumerable<TestItem?> deserialized =
            JsonSerializer.DeserializeAsyncPagedEnumerable<TestItem>(
                stream, s_jsonTypeInfo);

        var items = new List<TestItem?>();
        await foreach (TestItem? item in deserialized)
        {
            items.Add(item);
        }

        Assert.Equal(3, items.Count);
        Assert.Equal(1, items[0]?.Id);
        Assert.Equal("Alice", items[0]?.Name);
    }

    [Fact]
    public async Task DeserializeAsyncPagedEnumerable_FromStream_WithTopLevelValues()
    {
		TestItem[] items = new[] { new TestItem(1, "X"), new TestItem(2, "Y") };
        string json = JsonSerializer.Serialize(items, s_jsonTypeInfo.Options);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));

        IAsyncPagedEnumerable<TestItem?> deserialized =
            JsonSerializer.DeserializeAsyncPagedEnumerable<TestItem>(
                stream, topLevelValues: true, s_jsonTypeInfo);

        var result = new List<TestItem?>();
        await foreach (TestItem? item in deserialized)
        {
            result.Add(item);
        }

        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void DeserializeAsyncPagedEnumerable_FromStream_Null_ThrowsArgumentNull()
    {
        Stream stream = null!;
        Assert.Throws<ArgumentNullException>(() =>
            JsonSerializer.DeserializeAsyncPagedEnumerable<TestItem>(stream, s_jsonTypeInfo));
    }

    [Fact]
    public void DeserializeAsyncPagedEnumerable_FromStream_NullTypeInfo_ThrowsArgumentNull()
    {
        using var stream = new MemoryStream();
        JsonTypeInfo<TestItem> typeInfo = null!;
        Assert.Throws<ArgumentNullException>(() =>
            JsonSerializer.DeserializeAsyncPagedEnumerable<TestItem>(stream, typeInfo));
    }

    [Fact]
    public async Task DeserializeAsyncPagedEnumerable_FromPipeReader_ReadsItems()
    {
        var pipe = new Pipe();
        IAsyncPagedEnumerable<TestItem> paged = CreateTestPagedEnumerable();

        await JsonSerializer.SerializeAsyncPaged(
            pipe.Writer, paged, s_jsonTypeInfo);
        pipe.Writer.Complete();

        IAsyncPagedEnumerable<TestItem?> deserialized =
            JsonSerializer.DeserializeAsyncPagedEnumerable<TestItem>(
                pipe.Reader, s_jsonTypeInfo);

        var items = new List<TestItem?>();
        await foreach (TestItem? item in deserialized)
        {
            items.Add(item);
        }

        Assert.Equal(3, items.Count);
    }

    [Fact]
    public void DeserializeAsyncPagedEnumerable_FromPipeReader_Null_ThrowsArgumentNull()
    {
        PipeReader reader = null!;
        Assert.Throws<ArgumentNullException>(() =>
            JsonSerializer.DeserializeAsyncPagedEnumerable<TestItem>(reader, s_jsonTypeInfo));
    }

    [Fact]
    public void DeserializeAsyncPagedEnumerable_FromPipeReader_NullTypeInfo_ThrowsArgumentNull()
    {
        var pipe = new Pipe();
        JsonTypeInfo<TestItem> typeInfo = null!;
        Assert.Throws<ArgumentNullException>(() =>
            JsonSerializer.DeserializeAsyncPagedEnumerable<TestItem>(pipe.Reader, typeInfo));
    }

    [Fact]
    public async Task SerializeThenDeserialize_Roundtrip_PreservesItems()
    {
		TestItem[] originalItems = new[]
        {
            new TestItem(10, "Ten"),
            new TestItem(20, "Twenty"),
        };

		IAsyncPagedEnumerable<TestItem> originalPaged = AsyncPagedEnumerable.Create(
            originalItems.ToAsyncEnumerable(),
            _ => ValueTask.FromResult(Pagination.Create(5, 1, totalCount: 2)));

        var pipe = new Pipe();
        await JsonSerializer.SerializeAsyncPaged(
            pipe.Writer, originalPaged, s_jsonTypeInfo);
        await pipe.Writer.CompleteAsync();

        IAsyncPagedEnumerable<TestItem?> deserialized =
            JsonSerializer.DeserializeAsyncPagedEnumerable<TestItem>(
                pipe.Reader, s_jsonTypeInfo);

        var result = new List<TestItem?>();
        await foreach (TestItem? item in deserialized)
        {
            result.Add(item);
        }

        Assert.Equal(2, result.Count);
        Assert.Equal(10, result[0]?.Id);
        Assert.Equal("Ten", result[0]?.Name);
        Assert.Equal(20, result[1]?.Id);
    }

    [Fact]
    public async Task SerializeThenDeserialize_Roundtrip_PreservesPagination()
    {
		TestItem[] items = new[] { new TestItem(1, "A") };
        var pagination = Pagination.Create(1, 1, "cursor:abc", 1);

        var pipe = new Pipe();
        IAsyncPagedEnumerable<TestItem> paged = AsyncPagedEnumerable.Create(
            items.ToAsyncEnumerable(), _ => ValueTask.FromResult(pagination));

        await JsonSerializer.SerializeAsyncPaged(
            pipe.Writer, paged, s_jsonTypeInfo);
        await pipe.Writer.CompleteAsync();

        IAsyncPagedEnumerable<TestItem?> deserialized =
            JsonSerializer.DeserializeAsyncPagedEnumerable<TestItem>(
                pipe.Reader, s_jsonTypeInfo);

        Pagination result = await deserialized.GetPaginationAsync();
        Assert.Equal(1, result.PageSize);
        Assert.Equal(1, result.CurrentPage);
        Assert.Equal(1, result.TotalCount);
    }

    [Fact]
    public async Task SerializeAsyncPaged_WhenFirstItemThrows_DoesNotWriteToPipeWriter()
    {
        IAsyncPagedEnumerable<TestItem> paged = AsyncPagedEnumerable.Create(
            new FaultingAsyncEnumerable<TestItem>(),
            _ => ValueTask.FromResult(Pagination.Create(10, 1, totalCount: 3)));

        var pipe = new Pipe();

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            JsonSerializer.SerializeAsyncPaged(pipe.Writer, paged, s_jsonTypeInfo));

        Assert.Equal("Fault on first item", ex.Message);

        pipe.Writer.Complete();
        ReadResult result = await pipe.Reader.ReadAsync();
        Assert.True(result.Buffer.IsEmpty, "PipeWriter buffer must be empty when enumeration throws before any write");

        pipe.Reader.Complete();
    }

    [Fact]
    public async Task DeserializeAsyncPagedEnumerable_EmptyArray_ReturnsNoItems()
    {
        var pipe = new Pipe();
        IAsyncPagedEnumerable<int> empty = AsyncPagedEnumerable.Empty<int>(
            Pagination.Create(0, 0, totalCount: 0));

		JsonTypeInfo<int> intTypeInfo = new TestItemJsonContext().GetTypeInfo(typeof(int)) as JsonTypeInfo<int>
            ?? throw new InvalidOperationException();

        await JsonSerializer.SerializeAsyncPaged(
            pipe.Writer, empty, intTypeInfo);
        await pipe.Writer.CompleteAsync();

		IAsyncPagedEnumerable<int> deserialized =
            JsonSerializer.DeserializeAsyncPagedEnumerable<int>(
                pipe.Reader, intTypeInfo);

        var items = new List<int?>();
        await foreach (var item in deserialized)
        {
            items.Add(item);
        }

        Assert.Empty(items);
    }

    [Fact]
    public async Task SerializeAsyncPaged_ToStream_WhenTheSourceFaults_LeavesTheStreamOpen()
    {
        IAsyncPagedEnumerable<TestItem> paged = AsyncPagedEnumerable.Create(
            new FaultingAsyncEnumerable<TestItem>(),
            _ => ValueTask.FromResult(Pagination.Create(10, 1, totalCount: 3)));
        using var stream = new TrackingStream();

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            JsonSerializer.SerializeAsyncPaged(stream, paged, s_jsonTypeInfo));

        Assert.Equal("Fault on first item", ex.Message);
        Assert.False(stream.Disposed);
        Assert.Equal(0, stream.Length);
    }

    [Fact]
    public async Task DeserializeAsyncPagedEnumerable_FromStream_PaginationOnlyThenDispose_ClosesTheStream()
    {
        using var stream = new TrackingStream(await SerializeTestPayloadAsync());
        IAsyncPagedEnumerable<TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(stream, s_jsonTypeInfo);

        Pagination pagination = await sut.GetPaginationAsync();
        await sut.DisposeAsync();

        Assert.Equal(3, pagination.TotalCount);
        Assert.True(stream.Disposed);
    }

    [Fact]
    public async Task DeserializeAsyncPagedEnumerable_FromStream_EnumeratedThenDisposed_DoesNotThrow()
    {
        using var stream = new TrackingStream(await SerializeTestPayloadAsync());
        IAsyncPagedEnumerable<TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(stream, s_jsonTypeInfo);

        var items = new List<TestItem?>();
        await foreach (TestItem? item in sut)
        {
            items.Add(item);
        }

        // Enumerating to the end already released the stream; disposing afterwards completes the reader again.
        Assert.True(stream.Disposed);
        Assert.Null(await Record.ExceptionAsync(() => sut.DisposeAsync().AsTask()));
        Assert.Equal(3, items.Count);
    }

    [Fact]
    public async Task DeserializeAsyncPagedEnumerable_FromStream_SynchronousDispose_ClosesTheStream()
    {
        using var stream = new TrackingStream(await SerializeTestPayloadAsync());
        IAsyncPagedEnumerable<TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(stream, s_jsonTypeInfo);

        // Mirrors how a synchronous-only caller releases the sequence - AsyncPagedFactoryEnumerable<T>.Dispose
        // (System.AsyncPaged/AsyncPagedEnumerable.cs) does exactly this: (_inner as IDisposable)?.Dispose().
        (sut as IDisposable)?.Dispose();

        Assert.True(stream.Disposed);
    }

    [Fact]
    public async Task DeserializeAsyncPagedEnumerable_FromStream_SynchronousDisposeThenAsyncDispose_DoesNotThrow()
    {
        using var stream = new TrackingStream(await SerializeTestPayloadAsync());
        IAsyncPagedEnumerable<TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(stream, s_jsonTypeInfo);

        (sut as IDisposable)?.Dispose();

        Assert.True(stream.Disposed);
        Assert.Null(await Record.ExceptionAsync(() => sut.DisposeAsync().AsTask()));
    }

    [Fact]
    public async Task DeserializeAsyncPagedEnumerable_FromStream_SynchronousDispose_WaitsForAnInFlightPaginationRead()
    {
        using var stream = new GatedStream(await SerializeTestPayloadAsync());
        IAsyncPagedEnumerable<TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(stream, s_jsonTypeInfo);

        Task<Pagination> paginationTask = sut.GetPaginationAsync();

        // Wait until the pagination computation is genuinely blocked inside the gated read, so the assertion
        // right after Dispose() below is not a race against the computation ever starting.
        await stream.ReadStarted;

        (sut as IDisposable)?.Dispose();

        // The read the pagination computation is inside of has not returned yet: disposing synchronously must
        // not have raced ahead of it and closed the stream out from under that read.
        Assert.False(stream.Disposed);

        stream.ReleaseGate();

        // Disposing while the computation is in flight cancels it (Core's own documented contract for
        // Dispose); the released read then hits that cancellation and the pagination task ends up faulted
        // or cancelled rather than completed. That outcome is not what this test is about - only that the
        // read has now truly ended, which is what lets disposal proceed.
        _ = await Record.ExceptionAsync(() => paginationTask);

        // The gated read - and with it the pagination computation - has now ended. Disposal's own background
        // continuation (queued by the synchronous Dispose() above) is waiting on nothing else at this point,
        // so it completes very shortly after; poll briefly rather than asserting immediately for it.
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (!stream.Disposed && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.True(stream.Disposed);
    }

    private static async Task<byte[]> SerializeTestPayloadAsync()
    {
        using var buffer = new MemoryStream();
        await JsonSerializer.SerializeAsyncPaged(buffer, CreateTestPagedEnumerable(), s_jsonTypeInfo);
        return buffer.ToArray();
    }

    [Fact]
    public void ReadFromJsonAsAsyncPagedEnumerable_WithAContextMissingTheType_Throws()
    {
        using var content = new StringContent("{}");

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() =>
            content.ReadFromJsonAsAsyncPagedEnumerable<Guid>(new TestItemJsonContext()));

        Assert.Equal("The type 'System.Guid' is not registered in the provided JsonSerializerContext.", ex.Message);
    }

	[Fact]
	public void DeserializeAsyncPagedEnumerable_FromStream_SyncDisposeWhoseStreamFailsToClose_IsNotReportedAsUnobserved()
	{
		var failure = new IOException("stream close boom");
		List<UnobservedTaskExceptionEventArgs> unobserved = [];
		EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) =>
		{
			if (e.Exception.InnerExceptions.Contains(failure))
			{
				unobserved.Add(e);
				e.SetObserved();
			}
		};

		TaskScheduler.UnobservedTaskException += handler;
		try
		{
			DisposeOverAStreamThatFailsToClose(failure);

			for (int i = 0; i < 3; i++)
			{
				GC.Collect();
				GC.WaitForPendingFinalizers();
			}
		}
		finally
		{
			TaskScheduler.UnobservedTaskException -= handler;
		}

		// Dispose() completes the reader in the background; a failure closing the stream faulted a task nobody
		// held, which reported it to UnobservedTaskException once collected.
		Assert.Empty(unobserved);
	}

	// Not inlined, so nothing in the calling frame keeps the background disposal task reachable.
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
	private static void DisposeOverAStreamThatFailsToClose(Exception failure)
	{
		var stream = new FailingCloseStream("{\"pagination\":{},\"items\":[1]}"u8.ToArray(), failure);
		IAsyncPagedEnumerable<int> sequence = JsonSerializer.DeserializeAsyncPagedEnumerable(stream, TestItemJsonContext.Default.Int32);

		((IDisposable)sequence).Dispose();
	}

	private sealed class FailingCloseStream(byte[] buffer, Exception failure) : MemoryStream(buffer)
	{
		protected override void Dispose(bool disposing)
		{
			base.Dispose(disposing);
			throw failure;
		}
	}
}

file sealed class FaultingAsyncEnumerable<T> : IAsyncEnumerable<T>
{
    public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        => new FaultingAsyncEnumerator<T>();
}

file sealed class FaultingAsyncEnumerator<T> : IAsyncEnumerator<T>
{
    public T Current => default!;

    public ValueTask<bool> MoveNextAsync()
        => new(Task.FromException<bool>(new InvalidOperationException("Fault on first item")));

    public ValueTask DisposeAsync() => default;
}

file sealed class TrackingStream : MemoryStream
{
    public TrackingStream()
    {
    }

    public TrackingStream(byte[] buffer)
        : base(buffer)
    {
    }

    public bool Disposed { get; private set; }

    protected override void Dispose(bool disposing)
    {
        Disposed = true;
        base.Dispose(disposing);
    }
}

/// <summary>
/// A <see cref="MemoryStream"/> whose first read blocks until <see cref="ReleaseGate"/> is called, so a test
/// can deterministically observe a caller while it is genuinely still inside that read.
/// </summary>
file sealed class GatedStream(byte[] buffer) : MemoryStream(buffer)
{
    private readonly TaskCompletionSource _readStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool Disposed { get; private set; }

    /// <summary>Completes once the first read has started waiting on the gate.</summary>
    public Task ReadStarted => _readStarted.Task;

    /// <summary>Lets the first (and only) gated read proceed.</summary>
    public void ReleaseGate() => _gate.TrySetResult();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        _readStarted.TrySetResult();
        await _gate.Task.ConfigureAwait(false);
        return await base.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
    }

    protected override void Dispose(bool disposing)
    {
        Disposed = true;
        base.Dispose(disposing);
    }
}
