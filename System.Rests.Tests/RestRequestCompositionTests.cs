using System.Collections.ObjectModel;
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
	[Fact]
	public async Task Patch_SendsValuesOfAnyType_AsJsonPatch()
	{
		HttpRequestMessage? sent = null;
		string body = string.Empty;
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler(async (request, _) =>
		{
			sent = request;
			body = await request.Content!.ReadAsStringAsync();
			return new HttpResponseMessage(HttpStatusCode.NoContent);
		}));

		RestResponse response = await client.SendAsync(new PatchPersonRequest());

		Assert.True(response.Result.IsSuccess, response.Result.Exception?.ToString());
		Assert.Equal("application/json-patch+json", sent!.Content!.Headers.ContentType!.MediaType);
		Assert.Equal(
			"""[{"op":"replace","path":"/age","value":42},{"op":"add","path":"/tags","value":["a","b"]},{"op":"remove","path":"/nick"},{"op":"move","from":"/a","path":"/b"},{"op":"test","path":"/active","value":true}]""",
			body);
	}

	[Fact]
	public async Task Patch_ValueWithoutMetadata_IsAConfigurationError() =>
		await Assert.ThrowsAsync<RestConfigurationException>(() =>
			RestClientBehaviourTests.Client(RestResponseCompositionTests.Respond(HttpStatusCode.NoContent))
				.SendAsync(new PatchUnregisteredRequest()));

	public sealed record Unregistered(int X);
}

[RestPost("/rows")]
public sealed partial class CreateRowRequest : IRestString
{
	public object GetStringContent() => new Row(3);
}

[RestPatch("/people/1")]
public sealed partial class PatchPersonRequest : IRestPatch
{
	public Collection<IPatchOperation> PatchOperations { get; } =
	[
		RestSettings.Patch.Replace("/age", 42),
		RestSettings.Patch.Add("/tags", new[] { "a", "b" }),
		RestSettings.Patch.Remove("/nick"),
		RestSettings.Patch.Move("/a", "/b"),
		RestSettings.Patch.Test("/active", true)
	];
}

[RestPatch("/people/2")]
public sealed partial class PatchUnregisteredRequest : IRestPatch
{
	public Collection<IPatchOperation> PatchOperations { get; } =
		[RestSettings.Patch.Replace("/thing", new RestRequestCompositionTests.Unregistered(1))];
}
