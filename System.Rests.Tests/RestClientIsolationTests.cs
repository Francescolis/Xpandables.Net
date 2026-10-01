using System.Collections;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>
/// End-to-end sends through <see cref="RestClient"/>, pinning that nothing computed for one send —
/// or held by the client — reaches another caller.
/// <para>
/// A request built with <see cref="RestRequestBuilder"/> is meant to be kept (often in a static field)
/// and reused. Its path, authentication and headers factories read the caller's services. The
/// definition used to store their results in its own fields during attribute building and read them
/// back after the interceptors had awaited, so concurrent sends read each other's values: one user's
/// bearer token went out on another user's request.
/// </para>
/// </summary>
public sealed class RestClientIsolationTests
{
	private static readonly IRestRequest SharedRequest = RestRequestBuilder.Create()
		.Get(new Func<IServiceProvider, string>(sp => $"/users/{sp.GetRequiredService<CurrentUser>().Id}"))
		.RequiresAuthentication(sp => new AuthenticationHeaderValue("Bearer", sp.GetRequiredService<CurrentUser>().Id))
		.Build();

	[Fact]
	public async Task Concurrent_Sends_Of_A_Shared_Definition_Should_Carry_Their_Own_Caller_Values()
	{
		var handler = new EchoHandler();
		await using ServiceProvider provider = BuildProvider(handler);

		const int sends = 2_000;
		await Parallel.ForAsync(0, sends, new ParallelOptions { MaxDegreeOfParallelism = 32 }, async (i, ct) =>
		{
			await using AsyncServiceScope scope = provider.CreateAsyncScope();
			scope.ServiceProvider.GetRequiredService<CurrentUser>().Id = $"user-{i}";

			IRestClient client = scope.ServiceProvider.GetRequiredService<IRestClient>();
			using RestResponse response = await client.SendAsync(SharedRequest, ct);
			Assert.True(response.Result.IsSuccess);
		});

		Assert.Equal(sends, handler.Requests);
		Assert.Empty(handler.Mismatches);
	}

	[Fact]
	public void Built_Definition_Should_Not_Change_When_The_Builder_Or_Its_Inputs_Change()
	{
		ElementCollection headers = ElementCollection.With("X-Before", "1");
		var pathParameters = new Dictionary<string, string> { ["id"] = "1" };

		var builder = RestRequestBuilder.Create()
			.Get("/items/{id}")
			.WithHeaders(headers)
			.WithPathParameters(pathParameters);
		IRestRequest request = builder.Build();

		headers.Add("X-After", "2");
		pathParameters["id"] = "2";
		builder.WithPathParameter("extra", "3");

		Assert.DoesNotContain(((IRestHeader)request).GetHeaders(), entry => entry.Key == "X-After");
		Assert.Equal("1", ((IRestPathString)request).GetPathString()["id"]);
		Assert.False(((IRestPathString)request).GetPathString().ContainsKey("extra"));
	}

	[Fact]
	public void Built_Definition_Should_Not_Be_Writable_Through_What_It_Hands_Out()
	{
		IRestRequest request = RestRequestBuilder.Create()
			.Get("/items/{id}")
			.WithHeaders(ElementCollection.With("X-Original", "1"))
			.WithPathParameter("id", "1")
			.Build();

		IReadOnlyCollection<ElementEntry> handedOut = ((IRestHeader)request).GetHeaders();

		// R2: what is handed out is a read-only snapshot, not the definition's collection.
		Assert.False(handedOut is ICollection<ElementEntry> { IsReadOnly: false });
		Assert.Single(handedOut, entry => entry.Key == "X-Original");
		Assert.ThrowsAny<NotSupportedException>(() => ((IRestPathString)request).GetPathString()["id"] = "2");
	}

	[Fact]
	public async Task Failure_Result_Should_Not_Carry_The_Client_Default_Request_Headers()
	{
		var handler = new ThrowingHandler();
		await using ServiceProvider provider = BuildProvider(handler, client =>
			client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "secret-client-token"));

		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IRestClient restClient = scope.ServiceProvider.GetRequiredService<IRestClient>();

		IRestRequest request = RestRequestBuilder.Create().Get("/boom").Build();
		using RestResponse response = await restClient.SendAsync(request);

		Assert.False(response.Result.IsSuccess);
		Assert.False(response.Result.Headers.ContainsKey("Authorization"));
		Assert.DoesNotContain(response.Result.Headers, entry => entry.Values.ToString().Contains("secret-client-token", StringComparison.Ordinal));
	}

	[Fact]
	public async Task Attribute_Builder_Should_Receive_The_Caller_Scope_Not_The_Root()
	{
		var handler = new EchoHandler();
		await using ServiceProvider provider = BuildProvider(handler);

		await using AsyncServiceScope first = provider.CreateAsyncScope();
		await using AsyncServiceScope second = provider.CreateAsyncScope();

		var firstRequest = new ScopeRecordingRequest();
		var secondRequest = new ScopeRecordingRequest();

		using (RestResponse _ = await first.ServiceProvider.GetRequiredService<IRestClient>().SendAsync(firstRequest)) { }
		using (RestResponse _ = await second.ServiceProvider.GetRequiredService<IRestClient>().SendAsync(secondRequest)) { }

		Assert.Same(first.ServiceProvider.GetRequiredService<CurrentUser>(), firstRequest.SeenUser);
		Assert.Same(second.ServiceProvider.GetRequiredService<CurrentUser>(), secondRequest.SeenUser);
	}

	[Fact]
	public async Task Interceptors_Should_Be_Resolved_In_The_Caller_Scope()
	{
		var handler = new EchoHandler();
		await using ServiceProvider provider = BuildProvider(handler, interceptors: true);

		const int sends = 500;
		await Parallel.ForAsync(0, sends, new ParallelOptions { MaxDegreeOfParallelism = 16 }, async (i, ct) =>
		{
			await using AsyncServiceScope scope = provider.CreateAsyncScope();
			scope.ServiceProvider.GetRequiredService<CurrentUser>().Id = $"user-{i}";

			using RestResponse response = await scope.ServiceProvider.GetRequiredService<IRestClient>().SendAsync(SharedRequest, ct);
			Assert.True(response.Result.IsSuccess);
		});

		Assert.Equal(sends, handler.Requests);
		Assert.Empty(handler.Mismatches);
	}

	private static ServiceProvider BuildProvider(HttpMessageHandler handler, Action<HttpClient>? configure = null, bool interceptors = false)
	{
		var services = new ServiceCollection();
		if (interceptors)
		{
			services.AddXRestRequestInterceptor<UserHeaderInterceptor>();
		}

		services.AddScoped<CurrentUser>();
		services.AddSingleton(new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web) { TypeInfoResolver = RestClientTestsJsonContext.Default });
		services.AddXJsonSerializerContext();
		services.AddXRestAttributeProvider();
		services.AddXRestRequestComposers();
		services.AddXRestResponseComposers();
		services
			.AddXRestClient((_, client) =>
			{
				client.BaseAddress = new Uri("https://rest.test/");
				configure?.Invoke(client);
			})
			.ConfigurePrimaryHttpMessageHandler(() => handler);

		return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
	}

	/// <summary>
	/// A transient interceptor depending on a scoped service: it must see the caller's scope.
	/// </summary>
	public sealed class UserHeaderInterceptor(CurrentUser user) : IRestRequestInterceptor
	{
		public ValueTask InterceptAsync(RestRequestContext context, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(context);
			context.Message.Headers.TryAddWithoutValidation("X-User", user.Id);
			return ValueTask.CompletedTask;
		}
	}

	public sealed class CurrentUser
	{
		public string Id { get; set; } = "anonymous";
	}

	[RestGet("/scope")]
	private sealed class ScopeRecordingRequest : IRestRequest, IRestAttributeBuilder
	{
		public CurrentUser? SeenUser { get; private set; }

		public RestAttribute Build(IServiceProvider serviceProvider)
		{
			SeenUser = serviceProvider.GetRequiredService<CurrentUser>();
			return new RestAttribute { Method = RestSettings.Method.GET, Path = "/scope" };
		}
	}

	/// <summary>
	/// Answers 200 and records any request whose path and bearer token belong to different users.
	/// </summary>
	private sealed class EchoHandler : HttpMessageHandler
	{
		private int _requests;

		public int Requests => Volatile.Read(ref _requests);

		public ConcurrentQueue<string> Mismatches { get; } = new();

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Interlocked.Increment(ref _requests);

			string path = request.RequestUri!.AbsolutePath;
			if (path.StartsWith("/users/", StringComparison.Ordinal))
			{
				string pathUser = path["/users/".Length..];
				string? tokenUser = request.Headers.Authorization?.Parameter;
				if (!string.Equals(pathUser, tokenUser, StringComparison.Ordinal))
				{
					Mismatches.Enqueue($"{pathUser} sent token of {tokenUser}");
				}

				if (request.Headers.TryGetValues("X-User", out IEnumerable<string>? headerUsers)
					&& !headerUsers.All(headerUser => string.Equals(pathUser, headerUser, StringComparison.Ordinal)))
				{
					Mismatches.Enqueue($"{pathUser} sent interceptor header of {string.Join(',', headerUsers)}");
				}
			}

			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
		}
	}

	private sealed class ThrowingHandler : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			throw new HttpRequestException("connection refused");
	}
}
