using System.Net;

namespace System.Rests.Tests;

/// <summary>R2: a 204 or an empty body has no value, whatever the request kind and the composer order.</summary>
public sealed class RestResponseCompositionTests
{
	[Fact]
	public async Task StreamRequest_Real204_HasNoValue()
	{
		IRestClient client = RestClientBehaviourTests.Client(Respond(HttpStatusCode.NoContent));

		RestResponse response = await client.SendAsync(new RowsRequest());

		Assert.True(response.Result.IsSuccess);
		Assert.Equal(HttpStatusCode.NoContent, response.Result.StatusCode);
		Assert.Null(response.Result.GetObjectValue());
	}

	[Fact]
	public async Task PlainRequest_Real204_HasNoValue()
	{
		IRestClient client = RestClientBehaviourTests.Client(Respond(HttpStatusCode.NoContent));

		RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.Null(response.Result.GetObjectValue());
	}

	[Fact]
	public async Task PlainRequest_EmptyBodyOfUnknownLength_HasNoValue()
	{
		IRestClient client = RestClientBehaviourTests.Client(Respond(HttpStatusCode.OK));

		RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.True(response.Result.IsSuccess);
		Assert.Null(response.Result.GetObjectValue());
	}

	/// <summary>A response like SocketsHttpHandler's: no Content-Length, nothing buffered.</summary>
	internal static RestClientBehaviourTests.StubHandler Respond(HttpStatusCode status, byte[]? body = null, string? mediaType = null) =>
		new((_, _) =>
		{
			var content = new StreamContent(new UnknownLengthStream(body ?? []));
			if (mediaType is not null)
			{
				content.Headers.ContentType = new(mediaType);
			}

			return Task.FromResult(new HttpResponseMessage(status) { Content = content });
		});

	internal sealed class UnknownLengthStream(byte[] data) : MemoryStream(data)
	{
		public int Reads { get; private set; }

		public override bool CanSeek => false;

		public override int Read(byte[] buffer, int offset, int count)
		{
			Reads++;
			return base.Read(buffer, offset, count);
		}

		public override int Read(Span<byte> buffer)
		{
			Reads++;
			return base.Read(buffer);
		}

		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
		{
			Reads++;
			return base.ReadAsync(buffer, cancellationToken);
		}

		public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
		{
			Reads++;
			return base.ReadAsync(buffer, offset, count, cancellationToken);
		}
	}
}
