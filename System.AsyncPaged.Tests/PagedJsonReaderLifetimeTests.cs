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
using System.Text.Json.Serialization.Metadata;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Pins who releases the stream of a deserialized sequence and when: only the enumeration that reads the items,
/// never before a read in progress has ended; a cancelled wait leaves the items to a later enumeration.
/// </summary>
/// <remarks>Every test is ordered by <see cref="TaskCompletionSource"/> gates, never by delays.</remarks>
public sealed class PagedJsonReaderLifetimeTests
{
	private static readonly JsonTypeInfo<JsonExtensionsTests.TestItem> s_typeInfo =
		(JsonTypeInfo<JsonExtensionsTests.TestItem>)TestItemJsonContext.Default.GetTypeInfo(typeof(JsonExtensionsTests.TestItem))!;

	private const string Payload =
		"""{"pagination":{"TotalCount":3,"PageSize":3,"CurrentPage":1,"ContinuationToken":null},"items":[{"Id":1,"Name":"Alice"},{"Id":2,"Name":"Bob"},{"Id":3,"Name":"Carol"}]}""";

	private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(10);

	[Fact]
	public async Task AnEnumeratorDisposedBeforeReading_LeavesTheItemsToTheNextEnumeration()
	{
		IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = Deserialize(new MemoryStream(Encoding.UTF8.GetBytes(Payload)));

		await using (IAsyncPagedEnumerator<JsonExtensionsTests.TestItem?> unused = sut.GetAsyncEnumerator())
		{
		}

		Assert.Equal([1, 2, 3], await ReadIdsAsync(sut));
		Assert.Equal(3, (await sut.GetPaginationAsync()).TotalCount);
	}

	[Fact]
	public async Task ASecondEnumeratorDisposedMidEnumeration_DoesNotCloseTheStreamUnderTheFirst()
	{
		IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = Deserialize(new MemoryStream(Encoding.UTF8.GetBytes(Payload)));
		List<int> ids = [];

		await using IAsyncPagedEnumerator<JsonExtensionsTests.TestItem?> first = sut.GetAsyncEnumerator();
		Assert.True(await first.MoveNextAsync());
		ids.Add(first.Current!.Id);

		await using (IAsyncPagedEnumerator<JsonExtensionsTests.TestItem?> second = sut.GetAsyncEnumerator())
		{
			await Assert.ThrowsAsync<InvalidOperationException>(() => second.MoveNextAsync().AsTask());
		}

		while (await first.MoveNextAsync())
		{
			ids.Add(first.Current!.Id);
		}

		Assert.Equal([1, 2, 3], ids);
	}

	[Fact]
	public async Task AnEnumerationCancelledWhileTheHeaderIsRead_LeavesTheItemsToTheNextEnumeration()
	{
		var stream = new GatedStream(Encoding.UTF8.GetBytes(Payload));
		IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = Deserialize(stream);
		using CancellationTokenSource cancellation = new();

		await using (IAsyncPagedEnumerator<JsonExtensionsTests.TestItem?> enumerator = sut.GetAsyncEnumerator(cancellation.Token))
		{
			Task<bool> moving = enumerator.MoveNextAsync().AsTask();
			await stream.ReadStarted.WaitAsync(s_timeout);
			await cancellation.CancelAsync();
			_ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => moving);
		}

		stream.ReleaseGate();

		Assert.Equal([1, 2, 3], await ReadIdsAsync(sut).WaitAsync(s_timeout));
		Assert.Equal(3, (await sut.GetPaginationAsync()).TotalCount);
	}

	[Fact]
	public async Task AStreamThatAlwaysThrowsACancellation_IsReportedOnceWithoutRetrying()
	{
		var stream = new CancellingStream();
		IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = Deserialize(stream);

		_ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Run(() => ReadIdsAsync(sut)).WaitAsync(s_timeout));
		_ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Run(() => sut.GetPaginationAsync()).WaitAsync(s_timeout));
		Assert.Equal(1, stream.Reads);
	}

	[Fact]
	public async Task DisposingTheSequenceWhileTheEnumerationReadsTheHeader_ClosesTheStreamOnceTheReadHasEnded()
	{
		var stream = new GatedStream(Encoding.UTF8.GetBytes(Payload));
		IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = Deserialize(stream);
		IAsyncPagedEnumerator<JsonExtensionsTests.TestItem?> enumerator = sut.GetAsyncEnumerator();

		Task<bool> moving = enumerator.MoveNextAsync().AsTask();
		await stream.ReadStarted.WaitAsync(s_timeout);
		Task disposing = sut.DisposeAsync().AsTask();

		Assert.False(stream.Disposed);

		stream.ReleaseGate();
		await disposing.WaitAsync(s_timeout);
		_ = await Record.ExceptionAsync(() => moving);
		await enumerator.DisposeAsync();

		Assert.True(stream.Disposed);
	}

	[Fact]
	public async Task APipeReaderIsBorrowed_DisposingTheSequenceLeavesItOpen()
	{
		var pipe = new Pipe();
		_ = await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(Payload));
		IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(pipe.Reader, s_typeInfo);

		Assert.Equal(3, (await sut.GetPaginationAsync()).TotalCount);
		await sut.DisposeAsync();

		FlushResult flushed = await pipe.Writer.WriteAsync(" "u8.ToArray());
		Assert.False(flushed.IsCompleted);
	}

	private static IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> Deserialize(Stream stream) =>
		JsonSerializer.DeserializeAsyncPagedEnumerable(stream, s_typeInfo);

	private static async Task<List<int>> ReadIdsAsync(IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sequence)
	{
		List<int> ids = [];
		await foreach (JsonExtensionsTests.TestItem? item in sequence)
		{
			ids.Add(item!.Id);
		}

		return ids;
	}

	/// <summary>A stream whose first read waits for <see cref="ReleaseGate"/>, whatever the token says.</summary>
	private sealed class GatedStream(byte[] buffer) : MemoryStream(buffer)
	{
		private readonly TaskCompletionSource _readStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private int _reads;

		public bool Disposed { get; private set; }

		public Task ReadStarted => _readStarted.Task;

		public void ReleaseGate() => _gate.TrySetResult();

		public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
		{
			if (Interlocked.Increment(ref _reads) == 1)
			{
				_readStarted.TrySetResult();
				await _gate.Task.ConfigureAwait(false);
			}

			return await base.ReadAsync(buffer, CancellationToken.None).ConfigureAwait(false);
		}

		protected override void Dispose(bool disposing)
		{
			Disposed = true;
			base.Dispose(disposing);
		}
	}

	/// <summary>A stream whose every read throws a cancellation of its own (an internal timeout).</summary>
	private sealed class CancellingStream : MemoryStream
	{
		private int _reads;

		public int Reads => Volatile.Read(ref _reads);

		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
		{
			_ = Interlocked.Increment(ref _reads);
			throw new OperationCanceledException("The stream's own timeout.");
		}
	}
}
