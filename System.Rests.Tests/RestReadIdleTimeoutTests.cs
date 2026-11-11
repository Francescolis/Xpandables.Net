using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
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
		Assert.Throws<ArgumentOutOfRangeException>(() => new RestClientOptions { ReadIdleTimeout = TimeSpan.FromMilliseconds(-2) });
		TimeSpan longest = TimeSpan.FromMilliseconds(uint.MaxValue - 1);
		Assert.Equal(longest, new RestClientOptions { ReadIdleTimeout = longest }.ReadIdleTimeout);
		Assert.Throws<ArgumentOutOfRangeException>(() => new RestClientOptions { ReadIdleTimeout = longest + TimeSpan.FromTicks(1) });
	}

	[Fact] // A named client starts from the shared options, ReadIdleTimeout included (RestClientOptions.Copy)
	public void NamedClient_KeepsTheSharedReadIdleTimeout()
	{
		var services = new ServiceCollection();
		services.Configure<RestClientOptions>(options => options.ReadIdleTimeout = TimeSpan.FromSeconds(7));
		services.AddXRestClient("billing", (_, http) => http.BaseAddress = new Uri("http://billing/"));
		using ServiceProvider provider = services.BuildServiceProvider();

		RestClientOptions billing = provider.GetRequiredService<IOptionsMonitor<RestClientOptions>>().Get("billing");

		Assert.Equal(TimeSpan.FromSeconds(7), billing.ReadIdleTimeout);
	}

	[Fact(Timeout = 10_000)]
	public async Task AfterATimeout_ALaterReadOfTheAbortedBody_IsATimeoutException()
	{
		IRestClient client = Client(new AbortingStream(), "application/octet-stream", TimeSpan.FromMilliseconds(200));

		using RestResponse response = await client.SendAsync(new PingByIdRequest());
		Stream body = Assert.IsAssignableFrom<Stream>(response.Result.GetObjectValue());

		await Assert.ThrowsAsync<TimeoutException>(async () => await body.ReadAsync(new byte[16]));
		// The transport aborted the body on the timeout: the next read fails at once, with the same exception.
		await Assert.ThrowsAsync<TimeoutException>(async () => await body.ReadAsync(new byte[16]));
	}

	[Fact(Timeout = 10_000)]
	public async Task DisposingTheResponse_DuringARead_FailsThatReadWithTheTransportException()
	{
		var clock = new FakeTimeProvider();
		IRestClient client = Client(
			new AbortingStream(), "application/octet-stream", TimeSpan.FromSeconds(1),
			services => services.AddSingleton<TimeProvider>(clock));

		RestResponse response = await client.SendAsync(new PingByIdRequest());
		Stream body = Assert.IsAssignableFrom<Stream>(response.Result.GetObjectValue());

		ValueTask<int> read = body.ReadAsync(new byte[16]);
		response.Dispose();

		await Assert.ThrowsAsync<IOException>(async () => await read);
	}

	[Fact(Timeout = 10_000)]
	public async Task SynchronousRead_OverARealConnection_TimesOutWithinTheIdleTimeout()
	{
		using var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		var endpoint = (IPEndPoint)listener.LocalEndpoint;
		using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(9));

		// A server that announces 10 bytes, sends 2, then stalls with the connection open.
		Task server = Task.Run(async () =>
		{
			using Socket socket = await listener.AcceptSocketAsync(stop.Token);
			byte[] request = new byte[4096];
			int received = 0;
			while (!Encoding.ASCII.GetString(request, 0, received).Contains("\r\n\r\n", StringComparison.Ordinal))
			{
				int read = await socket.ReceiveAsync(request.AsMemory(received), stop.Token);
				Assert.NotEqual(0, read);
				received += read;
			}

			await socket.SendAsync(Encoding.ASCII.GetBytes(
				"HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\nContent-Length: 10\r\n\r\n\u0001\u0002"), stop.Token);
			await Task.Delay(Timeout.Infinite, stop.Token);
		});

		var handler = new SocketsHttpHandler
		{
			ConnectCallback = async (_, token) =>
			{
				var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
				await socket.ConnectAsync(endpoint, token);
				return new NetworkStream(socket, ownsSocket: true);
			},
		};
		IRestClient client = RestClientBehaviourTests.Client(handler, configure: services =>
			services.Configure<RestClientOptions>(options => options.ReadIdleTimeout = TimeSpan.FromMilliseconds(300)));

		using RestResponse response = await client.SendAsync(new PingByIdRequest());
		Stream body = Assert.IsAssignableFrom<Stream>(response.Result.GetObjectValue());

		Stopwatch elapsed = Stopwatch.StartNew();
		Exception? exception = await Task.Run(() =>
		{
			byte[] buffer = new byte[16];
			try
			{
				while (body.Read(buffer, 0, buffer.Length) > 0)
				{
				}

				return null;
			}
			catch (Exception thrown)
			{
				return thrown;
			}
		}).WaitAsync(TimeSpan.FromSeconds(8));
		elapsed.Stop();

		Assert.IsType<TimeoutException>(exception);
		// 300 ms of idle wait, not the ~2 s a drain of the aborted connection would add.
		Assert.InRange(elapsed.Elapsed, TimeSpan.Zero, TimeSpan.FromMilliseconds(1500));

		await stop.CancelAsync();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => server);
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
		IRestClient client = Client("application/octet-stream");

		using RestResponse response = await client.SendAsync(new PingByIdRequest());
		Stream body = Assert.IsAssignableFrom<Stream>(response.Result.GetObjectValue());

		await Task.Run(() =>
		{
			Assert.Throws<TimeoutException>(() => body.Read(new byte[16], 0, 16));
			Assert.Throws<TimeoutException>(() => body.Read(new byte[16].AsSpan()));
		}).WaitAsync(TimeSpan.FromSeconds(8));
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

		using var received = new StreamContent(new MemoryStream());
		Assert.Equal(received.ReadAsStream().GetType(), body.GetType());
	}

	// Resilience + C10: after SendAsync only the idle timeout governs the body, not AttemptTimeout.
	[Fact(Timeout = 15_000)]
	public async Task BinaryBody_OnAResilientClient_ReadMoreSlowlyThanTheAttemptTimeout_IsNotCut()
	{
		var chunks = Channel.CreateUnbounded<byte[]>();
		using ServiceProvider provider = RestResilienceTests.ResilientClient(
			new RestClientBehaviourTests.StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new StreamContent(new ChannelStream(chunks.Reader))
				{
					Headers = { ContentType = new("application/octet-stream") }
				},
			})),
			options =>
			{
				// A GET is retried: each attempt gets AttemptTimeout = 1 s (2 s over 4 attempts, never below 1 s).
				options.Timeout = TimeSpan.FromSeconds(2);
				options.ReadIdleTimeout = TimeSpan.FromSeconds(5);
				options.Retry = new RestRetryOptions { MaxRetryAttempts = 3, Delay = TimeSpan.Zero, JitterFactor = 0 };
			});
		Assert.Equal(TimeSpan.FromSeconds(1), provider.GetRequiredService<IOptions<RestClientOptions>>().Value.AttemptTimeout);

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PingByIdRequest());
		Stream body = Assert.IsAssignableFrom<Stream>(response.Result.GetObjectValue());
		byte[] buffer = new byte[16];

		// Two reads, each waiting 1.3 s for data: longer than the attempt timeout, and 2.6 s in all, longer than
		// Timeout.
		for (int i = 0; i < 2; i++)
		{
			ValueTask<int> read = body.ReadAsync(buffer);
			await Task.Delay(TimeSpan.FromMilliseconds(1300));
			Assert.True(chunks.Writer.TryWrite([1, 2]));
			Assert.Equal(2, await read);
		}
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

	// A stalled body that behaves as an HTTP/1.1 connection does: a cancelled read aborts it, so later reads throw
	// ObjectDisposedException; disposing it fails a pending read with an IOException.
	private sealed class AbortingStream : Stream
	{
		private readonly TaskCompletionSource<int> _disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private bool _aborted;

		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
		public override void Flush() { }
		public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
		public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
		{
			ObjectDisposedException.ThrowIf(_aborted, this);
			try
			{
				return await _disposed.Task.WaitAsync(cancellationToken);
			}
			catch (OperationCanceledException)
			{
				_aborted = true;
				throw;
			}
		}
		public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
			ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
		protected override void Dispose(bool disposing)
		{
			_aborted = true;
			_ = _disposed.TrySetException(new IOException("The connection was closed."));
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
