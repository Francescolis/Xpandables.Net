using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AspNetCore.AsyncPaged.Tests;

/// <summary>
/// The filter added by <c>WithXAsyncPagedSupport</c> on a real endpoint: the returned sequence is streamed with its
/// pagination, and the <see cref="IJsonSerializerContext"/> is resolved from each request (here a scoped one).
/// </summary>
public sealed class WithXAsyncPagedSupportTests
{
	[Theory]
	[InlineData("/items")]
	[InlineData("/group/items")]
	public async Task TheEndpointStreamsThePage_WithTheContextOfEachRequest(string path)
	{
		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
		builder.Logging.ClearProviders();
		_ = builder.Services.AddScoped<IJsonSerializerContext, CountingJsonSerializerContext>();
		await using WebApplication app = builder.Build();
		_ = app.UseRouting();
		_ = app.MapGet("/items", static () => Items().ToAsyncPagedEnumerable(2)).WithXAsyncPagedSupport<string>();
		_ = app.MapGroup("/group").WithXAsyncPagedSupport<RouteGroupBuilder, string>()
			.MapGet("/items", static () => Items().ToAsyncPagedEnumerable(2));
		_ = app.UseEndpoints(static _ => { });
		RequestDelegate pipeline = ((IApplicationBuilder)app).Build();
		CountingJsonSerializerContext.Created = 0;

		string first = await SendAsync(app, pipeline, path);
		string second = await SendAsync(app, pipeline, path);

		const string Expected = """{"pagination":{"totalCount":2,"pageSize":0,"currentPage":0,"continuationToken":null},"items":["a","b"]}""";
		Assert.Equal(Expected, first);
		Assert.Equal(Expected, second);
		Assert.Equal(2, CountingJsonSerializerContext.Created);
	}

	private static async Task<string> SendAsync(WebApplication app, RequestDelegate pipeline, string path)
	{
		using var body = new MemoryStream();
		var context = new DefaultHttpContext();
		context.Request.Method = "GET";
		context.Request.Path = path;
		context.Response.Body = body;
		await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
		context.RequestServices = scope.ServiceProvider;

		await pipeline(context);

		Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
		return Encoding.UTF8.GetString(body.ToArray());
	}

	private static async IAsyncEnumerable<string> Items()
	{
		yield return "a";
		await Task.Yield();
		yield return "b";
	}

	private sealed class CountingJsonSerializerContext : IJsonSerializerContext
	{
		internal static int Created;

		public CountingJsonSerializerContext() => Interlocked.Increment(ref Created);

		public JsonSerializerOptions SerializerOptions { get; } = new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

		public JsonTypeInfo ResolveJsonTypeInfo(Type type) => SerializerOptions.GetTypeInfo(type);
	}
}
