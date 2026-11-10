using System.Collections;
using System.Net;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>C6: with an idempotency key header configured, a replayable POST or PATCH carries one key on every attempt and is retried.</summary>
public sealed class RestIdempotencyKeyTests
{
	[Fact]
	public async Task Post_WithTheHeaderConfigured_CarriesOneKey_AndIsRetried()
	{
		var keys = new List<string?>();
		using ServiceProvider provider = RestResilienceTests.ResilientClient(Recording(keys), options => options.Retry =
			new RestRetryOptions { MaxRetryAttempts = 2, Delay = TimeSpan.Zero, JitterFactor = 0, IdempotencyKeyHeader = "Idempotency-Key" });

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PostBytesRequest());

		Assert.Equal(HttpStatusCode.Created, response.Result.StatusCode);
		Assert.Equal(2, keys.Count);
		Assert.True(Guid.TryParse(keys[0], out _));
		Assert.Equal(keys[0], keys[1]);
	}

	[Fact]
	public async Task Post_WithoutTheOption_IsSentOnce_WithoutKey()
	{
		var keys = new List<string?>();
		using ServiceProvider provider = RestResilienceTests.ResilientClient(Recording(keys), options => options.Retry =
			new RestRetryOptions { MaxRetryAttempts = 2, Delay = TimeSpan.Zero, JitterFactor = 0 });

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PostBytesRequest());

		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.Result.StatusCode);
		Assert.Equal([null], keys);
	}

	[Fact]
	public async Task Post_WithANonSeekableBody_GetsNoKey_AndIsSentOnce()
	{
		var keys = new List<string?>();
		using ServiceProvider provider = RestResilienceTests.ResilientClient(Recording(keys), options => options.Retry =
			new RestRetryOptions { MaxRetryAttempts = 2, Delay = TimeSpan.Zero, JitterFactor = 0, IdempotencyKeyHeader = "Idempotency-Key" });

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(
			new PostStreamRequest(new RestResponseCompositionTests.UnknownLengthStream([1])));

		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.Result.StatusCode);
		Assert.Equal([null], keys);
	}

	[Fact]
	public async Task Post_WhoseKeyIsAlreadySet_KeepsTheCallersValue_AndIsRetried()
	{
		var keys = new List<string?>();
		using ServiceProvider provider = RestResilienceTests.ResilientClient(Recording(keys), options => options.Retry =
			new RestRetryOptions { MaxRetryAttempts = 2, Delay = TimeSpan.Zero, JitterFactor = 0, IdempotencyKeyHeader = "Idempotency-Key" });

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new KeyedPostRequest());

		Assert.Equal(HttpStatusCode.Created, response.Result.StatusCode);
		Assert.Equal(["mine", "mine"], keys);
	}

	[Fact]
	public async Task Patch_WithTheHeaderConfigured_GetsAKey_AndIsRetried()
	{
		var keys = new List<string?>();
		using ServiceProvider provider = RestResilienceTests.ResilientClient(Recording(keys), options => options.Retry =
			new RestRetryOptions { MaxRetryAttempts = 2, Delay = TimeSpan.Zero, JitterFactor = 0, IdempotencyKeyHeader = "Idempotency-Key" });

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PatchBytesRequest());

		Assert.Equal(HttpStatusCode.Created, response.Result.StatusCode);
		Assert.Equal(2, keys.Count);
		Assert.True(Guid.TryParse(keys[0], out _));
		Assert.Equal(keys[0], keys[1]);
	}

	[Fact]
	public void IdempotencyKeyHeader_IsNullByDefault() => Assert.Null(new RestRetryOptions().IdempotencyKeyHeader);

	// Records the key of each attempt; answers 503 to the first one.
	private static RestClientBehaviourTests.StubHandler Recording(List<string?> keys) => new((request, _) =>
	{
		keys.Add(request.Headers.TryGetValues("Idempotency-Key", out IEnumerable<string>? values) ? values.Single() : null);
		return Task.FromResult(new HttpResponseMessage(keys.Count == 1 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.Created));
	});
}

[RestPost("/payments", BodyFormat = RestSettings.BodyFormat.ByteArray, IsSecured = false)]
public sealed partial class PostBytesRequest : IRestByteArray
{
	public ByteArrayContent GetByteArrayContent() => new([1, 2]);
}

[RestPost("/uploads", BodyFormat = RestSettings.BodyFormat.Stream, IsSecured = false)]
public sealed partial class PostStreamRequest(Stream body) : IRestStream
{
	public Stream GetStream() => body;
}

[RestPatch("/payments", BodyFormat = RestSettings.BodyFormat.ByteArray, IsSecured = false)]
public sealed partial class PatchBytesRequest : IRestByteArray
{
	public ByteArrayContent GetByteArrayContent() => new([1, 2]);
}

[RestPost("/keyed", Location = RestSettings.Location.Header, IsSecured = false)]
public sealed partial class KeyedPostRequest : IRestHeader
{
	public IReadOnlyCollection<ElementEntry> GetHeaders() => ElementCollection.With([new ElementEntry("Idempotency-Key", "mine")]);
}

[RestPost("/keyed-uploads", Location = RestSettings.Location.Body | RestSettings.Location.Header, BodyFormat = RestSettings.BodyFormat.Stream, IsSecured = false)]
public sealed partial class KeyedPostStreamRequest(Stream body) : IRestStream, IRestHeader
{
	public Stream GetStream() => body;

	public IReadOnlyCollection<ElementEntry> GetHeaders() => ElementCollection.With([new ElementEntry("Idempotency-Key", "mine")]);
}
