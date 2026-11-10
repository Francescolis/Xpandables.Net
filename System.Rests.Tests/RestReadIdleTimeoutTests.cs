using System.Net;
using System.Threading.Channels;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace System.Rests.Tests;

/// <summary>C10: a body the caller reads after the send returned fails a read that waits too long for data.</summary>
public sealed class RestReadIdleTimeoutTests
{
	[Fact(Timeout = 10_000)]
	public async Task BinaryBody_WithNoProgress_ThrowsATimeoutException()
	{
		IRestClient client = Client("application/octet-stream");

		using RestResponse response = await client.SendAsync(new PingByIdRequest());
		Stream body = Assert.IsAssignableFrom<Stream>(response.Result.GetObjectValue());

		await Assert.ThrowsAsync<TimeoutException>(async () => await body.ReadAsync(new byte[16]));
	}

	[Fact(Timeout = 10_000)]
	public async Task StreamedBody_WithNoProgress_ThrowsATimeoutException()
	{
		IRestClient client = Client("application/json");

		using RestResponse response = await client.SendAsync(new RowsRequest());
		var rows = Assert.IsAssignableFrom<IAsyncEnumerable<Row?>>(response.Result.GetObjectValue());

		await Assert.ThrowsAsync<TimeoutException>(async () =>
		{
			await foreach (Row? _ in rows)
			{
			}
		});
	}

	[Fact]
	public void ReadIdleTimeout_IsPositiveOrInfinite()
	{
		Assert.Equal(TimeSpan.FromSeconds(30), new RestClientOptions().ReadIdleTimeout);
		Assert.Equal(Timeout.InfiniteTimeSpan, new RestClientOptions { ReadIdleTimeout = Timeout.InfiniteTimeSpan }.ReadIdleTimeout);
		Assert.Throws<ArgumentOutOfRangeException>(() => new RestClientOptions { ReadIdleTimeout = TimeSpan.Zero });
	}

	[Fact(Timeout = 10_000)]
	public async Task BinaryBody_ArrayRead_ThrowsATimeoutException_AndEachReadWaitsAgain()
	{
		IRestClient client = Client("application/octet-stream");

		using RestResponse response = await client.SendAsync(new PingByIdRequest());
		Stream body = Assert.IsAssignableFrom<Stream>(response.Result.GetObjectValue());

		Assert.False(body.CanSeek);
		Assert.Throws<NotSupportedException>(() => body.Length);
		await Assert.ThrowsAsync<TimeoutException>(() => body.ReadAsync(new byte[16], 0, 16));
		await Assert.ThrowsAsync<TimeoutException>(() => body.ReadAsync(new byte[16], 0, 16));
	}

	[Fact(Timeout = 10_000)]
	public async Task BinaryBody_SynchronousRead_WithNoProgress_ThrowsATimeoutException()
	{
		using var stalled = new BlockingStream();
		IRestClient client = Client(stalled, "application/octet-stream", TimeSpan.FromMilliseconds(200));

		using RestResponse response = await client.SendAsync(new PingByIdRequest());
		Stream body = Assert.IsAssignableFrom<Stream>(response.Result.GetObjectValue());

		Assert.Throws<TimeoutException>(() => body.Read(new byte[16], 0, 16));
	}

	[Fact(Timeout = 10_000)]
	public async Task EachReadThatReceivesData_RestartsTheWait()
	{
		var clock = new FakeTimeProvider();
		var chunks = Channel.CreateUnbounded<byte[]>();
		IRestClient client = Client(
			new ChannelStream(chunks.Reader), "application/octet-stream", TimeSpan.FromSeconds(1),
			services => services.AddSingleton<TimeProvider>(clock));

		using RestResponse response = await client.SendAsync(new PingByIdRequest());
		Stream body = Assert.IsAssignableFrom<Stream>(response.Result.GetObjectValue());
		byte[] buffer = new byte[16];

		// Two reads, each 0.8 s apart: 1.6 s in all, longer than the idle timeout, but no read waits 1 s.
		for (int i = 0; i < 2; i++)
		{
			ValueTask<int> read = body.ReadAsync(buffer);
			clock.Advance(TimeSpan.FromMilliseconds(800));
			Assert.True(chunks.Writer.TryWrite([1, 2]));
			Assert.Equal(2, await read);
		}

		ValueTask<int> stalled = body.ReadAsync(buffer);
		clock.Advance(TimeSpan.FromSeconds(1));
		await Assert.ThrowsAsync<TimeoutException>(async () => await stalled);
	}

	[Fact(Timeout = 10_000)]
	public async Task CallerCancellation_IsAnOperationCanceledException_AndTheNextReadStillWorks()
	{
		var clock = new FakeTimeProvider();
		var chunks = Channel.CreateUnbounded<byte[]>();
		IRestClient client = Client(
			new ChannelStream(chunks.Reader), "application/octet-stream", TimeSpan.FromSeconds(1),
			services => services.AddSingleton<TimeProvider>(clock));

		using RestResponse response = await client.SendAsync(new PingByIdRequest());
		Stream body = Assert.IsAssignableFrom<Stream>(response.Result.GetObjectValue());
		byte[] buffer = new byte[16];

		using var cts = new CancellationTokenSource();
		ValueTask<int> read = body.ReadAsync(buffer, cts.Token);
		await cts.CancelAsync();
		OperationCanceledException exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await read);
		Assert.Equal(cts.Token, exception.CancellationToken);

		Assert.True(chunks.Writer.TryWrite([7]));
		Assert.Equal(1, await body.ReadAsync(buffer));
	}

	[Fact(Timeout = 10_000)]
	public async Task InfiniteReadIdleTimeout_LeavesTheBodyAsReceived()
	{
		var chunks = Channel.CreateUnbounded<byte[]>();
		IRestClient client = Client(
			new ChannelStream(chunks.Reader), "application/octet-stream", Timeout.InfiniteTimeSpan);

		using RestResponse response = await client.SendAsync(new PingByIdRequest());
		Stream body = Assert.IsAssignableFrom<Stream>(response.Result.GetObjectValue());

		Assert.DoesNotContain("IdleTimeout", body.GetType().Name, StringComparison.Ordinal);
	}

	private static IRestClient Client(string mediaType) =>
		Client(new StalledStream(), mediaType, TimeSpan.FromMilliseconds(200));

	private static IRestClient Client(
		Stream body, string mediaType, TimeSpan readIdleTimeout, Action<IServiceCollection>? configure = null) =>
		RestClientBehaviourTests.Client(
			new RestClientBehaviourTests.StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new StreamContent(body) { Headers = { ContentType = new(mediaType) } },
			})),
			configure: services =>
			{
				services.Configure<RestClientOptions>(options => options.ReadIdleTimeout = readIdleTimeout);
				configure?.Invoke(services);
			});

	// A server that sent its headers and then nothing.
	private sealed class StalledStream : Stream
	{
		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
		public override void Flush() { }
		public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
		public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
		{
			await Task.Delay(Timeout.Infinite, cancellationToken);
			return 0;
		}
		public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
			ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
	}

	// A synchronous read that blocks until the stream is disposed, as a socket read does.
	private sealed class BlockingStream : Stream
	{
		private readonly ManualResetEventSlim _disposed = new();

		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
		public override void Flush() { }
		public override int Read(byte[] buffer, int offset, int count)
		{
			_disposed.Wait(TimeSpan.FromSeconds(8));
			throw new ObjectDisposedException(nameof(BlockingStream));
		}
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
		protected override void Dispose(bool disposing)
		{
			_disposed.Set();
			base.Dispose(disposing);
		}
	}

	// Data arrives when the test writes a chunk.
	private sealed class ChannelStream(ChannelReader<byte[]> chunks) : Stream
	{
		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
		public override void Flush() { }
		public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
		public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
		{
			byte[] chunk = await chunks.ReadAsync(cancellationToken);
			chunk.CopyTo(buffer);
			return chunk.Length;
		}
		public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
			ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
	}
}
