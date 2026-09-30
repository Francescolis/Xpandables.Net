using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using System.Rests.ResponseBuilders;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>The runtime findings of the System.Rests R1 final review, each pinned by the scenario that exposed it.</summary>
public sealed partial class RestReviewFindingsTests
{
	[Fact] // I3: the deserializer is the request's own, not the one of another request sharing its result type
	public async Task StreamComposer_UsesTheDeserializerOfItsOwnRequest()
	{
		IRestResponseComposer composer = StreamComposer(new ServiceCollection().AddXRestResponseComposers());

		Assert.Equal(new[] { 1 }, await ComposeAsync(composer, new SharedA()));
		Assert.Equal(new[] { 2 }, await ComposeAsync(composer, new SharedB()));
	}

	[Fact] // M13: the stream composer registered on its own still finds the generated deserializer
	public async Task StreamComposer_RegisteredAlone_ComposesThroughTheRequest()
	{
		IRestResponseComposer composer = StreamComposer(new ServiceCollection().AddTransient<IRestResponseComposer, RestResponseStreamComposer>());

		RestResponse response = await composer.ComposeAsync(Context(new RowsRequest(), "[{\"Id\":7}]"));
		var rows = Assert.IsAssignableFrom<IAsyncEnumerable<Row?>>(response.Result.GetObjectValue());

		Assert.Equal([7], (await rows.ToListAsync()).Select(row => row!.Id));
	}

	[Fact] // M12: registering the composers twice registers each once
	public void Composers_RegisteredTwice_AreRegisteredOnce()
	{
		ServiceProvider services = new ServiceCollection()
			.AddSingleton<IJsonSerializerContext>(Json())
			.AddXRestRequestComposers().AddXRestRequestComposers()
			.AddXRestResponseComposers().AddXRestResponseComposers()
			.BuildServiceProvider();

		IRestRequestComposer[] requestComposers = [.. services.GetServices<IRestRequestComposer>()];
		IRestResponseComposer[] responseComposers = [.. services.GetServices<IRestResponseComposer>()];
		Assert.Equal(requestComposers.Length, requestComposers.Select(composer => composer.GetType()).Distinct().Count());
		Assert.Equal(responseComposers.Length, responseComposers.Select(composer => composer.GetType()).Distinct().Count());
	}

	[Fact] // M14 / Review Focus 5: the caller cancelling while the body streams
	public async Task CallerCancellation_WhileTheBodyStreams_Surfaces()
	{
		using var cancel = new CancellationTokenSource();
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler((_, _) =>
			Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new StreamContent(new StallingStream("[{\"Id\":1},"u8.ToArray()))
				{
					Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json") },
				},
			})));

		using RestResponse response = await client.SendAsync(new RowsRequest(), cancel.Token);
		var rows = Assert.IsAssignableFrom<IAsyncEnumerable<Row?>>(response.Result.GetObjectValue());

		await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
		{
			await foreach (Row? _ in rows)
			{
				await cancel.CancelAsync();
			}
		});
	}

	private static IRestResponseComposer StreamComposer(IServiceCollection services) =>
		services.AddSingleton<IJsonSerializerContext>(Json()).BuildServiceProvider()
			.GetServices<IRestResponseComposer>().OfType<RestResponseStreamComposer>().Single();

	private static DefaultJsonSerializerContext Json() =>
		new(new JsonSerializerOptions { TypeInfoResolver = RestClientTestsJsonContext.Default });

	private static RestResponseContext Context(IRestRequest request, string json) => new()
	{
		Request = request,
		Message = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") },
		IsAborted = false,
	};

	private static async Task<int[]> ComposeAsync(IRestResponseComposer composer, IRestRequest request)
	{
		RestResponse response = await composer.ComposeAsync(Context(request, "[]"));
		var items = Assert.IsAssignableFrom<IAsyncEnumerable<Shared?>>(response.Result.GetObjectValue());
		return [.. (await items.ToListAsync()).Select(item => item!.Id)];
	}

	public sealed record Shared(int Id);

	// Two requests sharing one result type, each with its own deserializer.
	[RestGet("/a")]
	private sealed partial class SharedA : IRestRequestStream<Shared>, IRestStreamDeserializer<Shared>
	{
		public IAsyncEnumerable<Shared?> DeserializeAsAsyncEnumerable(HttpContent content, JsonTypeInfo<Shared> jsonTypeInfo, CancellationToken cancellationToken = default) =>
			AsyncEnumerable.ToAsyncEnumerable<Shared?>([new Shared(1)]);
	}

	[RestGet("/b")]
	private sealed partial class SharedB : IRestRequestStream<Shared>, IRestStreamDeserializer<Shared>
	{
		public IAsyncEnumerable<Shared?> DeserializeAsAsyncEnumerable(HttpContent content, JsonTypeInfo<Shared> jsonTypeInfo, CancellationToken cancellationToken = default) =>
			AsyncEnumerable.ToAsyncEnumerable<Shared?>([new Shared(2)]);
	}

	/// <summary>Serves its bytes, then waits until the reader's token is cancelled.</summary>
	private sealed class StallingStream(byte[] head) : Stream
	{
		private int _position;

		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => _position; set => throw new NotSupportedException(); }

		public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
		{
			if (_position < head.Length)
			{
				int count = Math.Min(buffer.Length, head.Length - _position);
				head.AsMemory(_position, count).CopyTo(buffer);
				_position += count;
				return count;
			}

			await Task.Delay(Timeout.Infinite, cancellationToken);
			return 0;
		}

		public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
		public override void Flush() { }
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
	}
}
