using System.Net;
using System.Results;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>C9: a request interceptor runs after the composers, sees what is sent, and can answer in place of the server.</summary>
public sealed partial class RestInterceptorTests
{
	[Fact]
	public async Task Interceptor_SeesTheComposedMessage()
	{
		var seen = new Seen();
		IRestClient client = RestClientBehaviourTests.Client(
			new RestClientBehaviourTests.StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent))),
			configure: services => services.AddSingleton(seen).AddXRestRequestInterceptor<Recording>());

		using RestResponse response = await client.SendAsync(new RowBytesRequest());

		Assert.Equal(1, seen.Calls);
		Assert.Equal("/rows/7", seen.Uri);
		Assert.Equal(3, seen.BodyLength);
	}

	[Fact]
	public async Task Response_ShortCircuits_AndLaterInterceptorsDoNotRun()
	{
		var seen = new Seen();
		int sends = 0;
		IRestClient client = RestClientBehaviourTests.Client(
			new RestClientBehaviourTests.StubHandler((_, _) =>
			{
				sends++;
				return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
			}),
			configure: services => services
				.AddSingleton(seen)
				.AddXRestRequestInterceptor<Answering>()
				.AddXRestRequestInterceptor<Recording>());

		using RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.Equal(HttpStatusCode.Accepted, response.Result.StatusCode);
		Assert.Equal(0, seen.Calls);
		Assert.Equal(0, sends);
	}

	[Fact]
	public void ResponseContext_IsSealed() => Assert.True(typeof(RestResponseContext).IsSealed);

	public sealed class Seen
	{
		public int Calls { get; set; }

		public string? Uri { get; set; }

		public long? BodyLength { get; set; }
	}

	private sealed class Answering : IRestRequestInterceptor
	{
		public int Order => 0;

		public ValueTask<RestResponse?> InterceptAsync(RestRequestContext context, CancellationToken cancellationToken = default) =>
			ValueTask.FromResult<RestResponse?>(new RestResponse
			{
				Version = HttpVersion.Version11,
				Result = Result.Success(HttpStatusCode.Accepted),
			});
	}

	private sealed class Recording(Seen seen) : IRestRequestInterceptor
	{
		public int Order => 1;

		public ValueTask<RestResponse?> InterceptAsync(RestRequestContext context, CancellationToken cancellationToken = default)
		{
			seen.Calls++;
			seen.Uri = context.Message.RequestUri?.OriginalString;
			seen.BodyLength = context.Message.Content?.Headers.ContentLength;
			return default;
		}
	}

	[RestPost("/rows/{id}", Location = RestSettings.Location.Path | RestSettings.Location.Body,
		BodyFormat = RestSettings.BodyFormat.ByteArray, IsSecured = false)]
	public sealed partial class RowBytesRequest : IRestPathString, IRestByteArray
	{
		public IDictionary<string, string> GetPathString() => new Dictionary<string, string> { ["id"] = "7" };

		public ByteArrayContent GetByteArrayContent() => new([1, 2, 3]);
	}
}
