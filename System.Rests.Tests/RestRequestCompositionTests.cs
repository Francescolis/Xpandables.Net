using System.Net;

namespace System.Rests.Tests;

/// <summary>R2 request composition.</summary>
public sealed class RestRequestCompositionTests
{
	[Fact]
	public async Task JsonBody_IsSentAsUtf8Bytes_WithItsLength()
	{
		HttpRequestMessage? sent = null;
		byte[] sentBody = [];
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler(async (request, _) =>
		{
			sent = request;
			sentBody = await request.Content!.ReadAsByteArrayAsync();
			return new HttpResponseMessage(HttpStatusCode.NoContent);
		}));

		await client.SendAsync(new CreateRowRequest());

		Assert.IsType<ByteArrayContent>(sent!.Content);
		Assert.Equal("application/json; charset=utf-8", sent.Content!.Headers.ContentType!.ToString());
		Assert.Equal(sentBody.Length, sent.Content.Headers.ContentLength);
		Assert.Equal("""{"Id":3}""", System.Text.Encoding.UTF8.GetString(sentBody));
	}
}

[RestPost("/rows")]
public sealed partial class CreateRowRequest : IRestString
{
	public object GetStringContent() => new Row(3);
}
