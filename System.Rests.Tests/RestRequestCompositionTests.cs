using System.Collections;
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


	[Fact]
	public async Task ContentHeader_GivenThroughIRestHeader_ReachesTheBody()
	{
		HttpRequestMessage? sent = null;
		IRestClient client = RestClientBehaviourTests.Client(Capture(request => sent = request));

		await client.SendAsync(new NoteRequest());

		Assert.Contains("fr", sent!.Content!.Headers.ContentLanguage);
	}

	[Fact] // Review Focus 4
	public async Task ContentHeader_WithoutBody_IsIgnored()
	{
		HttpRequestMessage? sent = null;
		IRestClient client = RestClientBehaviourTests.Client(Capture(request => sent = request));

		RestResponse response = await client.SendAsync(new HeaderOnlyRequest());

		Assert.True(response.Result.IsSuccess, response.Result.Exception?.ToString());
		Assert.Equal("1", sent!.Headers.GetValues("X-Trace").Single());
	}

	[Fact]
	public async Task Accept_WithAListAndQualities_IsSent()
	{
		HttpRequestMessage? sent = null;
		IRestClient client = RestClientBehaviourTests.Client(Capture(request => sent = request));

		RestResponse response = await client.SendAsync(new NegotiatingRequest());

		Assert.True(response.Result.IsSuccess, response.Result.Exception?.ToString());
		Assert.Equal(2, sent!.Headers.Accept.Count);
	}

	[Fact]
	public async Task ContentType_WithParameters_IsSent()
	{
		HttpRequestMessage? sent = null;
		IRestClient client = RestClientBehaviourTests.Client(Capture(request => sent = request));

		RestResponse response = await client.SendAsync(new CharsetRequest());

		Assert.True(response.Result.IsSuccess, response.Result.Exception?.ToString());
		Assert.Equal("application/json", sent!.Content!.Headers.ContentType!.MediaType);
		Assert.Equal("utf-16", sent.Content.Headers.ContentType.CharSet);
	}

	[Fact]
	public async Task MalformedAccept_IsAConfigurationError() =>
		await Assert.ThrowsAsync<RestConfigurationException>(() =>
			RestClientBehaviourTests.Client(Capture(_ => { })).SendAsync(new MalformedAcceptRequest()));

	[Fact]
	public async Task CookieValues_AreEscaped()
	{
		HttpRequestMessage? sent = null;
		IRestClient client = RestClientBehaviourTests.Client(Capture(request => sent = request));

		await client.SendAsync(new CookieRequest());

		Assert.Equal("s=a%3Bb%3Dc", sent!.Headers.GetValues("Cookie").Single());
	}

	private static RestClientBehaviourTests.StubHandler Capture(Action<HttpRequestMessage> capture) =>
		new((request, _) =>
		{
			capture(request);
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
		});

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

[RestPost("/notes", Location = RestSettings.Location.Body | RestSettings.Location.Header)]
public sealed partial class NoteRequest : IRestString, IRestHeader
{
	public object GetStringContent() => new Row(1);
	public IReadOnlyCollection<ElementEntry> GetHeaders() => ElementCollection.With("Content-Language", "fr");
}

[RestGet("/trace", Location = RestSettings.Location.Header)]
public sealed partial class HeaderOnlyRequest : IRestHeader
{
	public IReadOnlyCollection<ElementEntry> GetHeaders() => ElementCollection.With([new ElementEntry("X-Trace", "1"), new ElementEntry("Content-Language", "fr")]);
}

[RestGet("/negotiate", Accept = "application/json, text/plain;q=0.5")]
public sealed partial class NegotiatingRequest : IRestRequest;

[RestPost("/charset", ContentType = "application/json; charset=utf-16")]
public sealed partial class CharsetRequest : IRestString
{
	public object GetStringContent() => new Row(2);
}

[RestGet("/bad", Accept = "not a media type")]
public sealed partial class MalformedAcceptRequest : IRestRequest;

[RestGet("/cookie", Location = RestSettings.Location.Cookie)]
public sealed partial class CookieRequest : IRestCookie
{
	public IDictionary<string, object?> GetCookieHeaderValue() => new Dictionary<string, object?> { ["s"] = "a;b=c" };
}
