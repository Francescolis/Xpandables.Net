using System.Text;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AspNetCore.Benchmarks;

/// <summary>
/// A web application's request pipeline (routing, middleware, endpoints, filters, serialization), invoked in memory with
/// a fresh <see cref="HttpContext"/> and request scope per request, as the server would: the network and the server are
/// out of the measurement, and both sides of a comparison go through the same pipeline.
/// </summary>
internal sealed class WebPipeline : IAsyncDisposable
{
	private readonly WebApplication _app;
	private readonly RequestDelegate _pipeline;
	private readonly IServiceScopeFactory _scopes;

	private WebPipeline(WebApplication app)
	{
		_app = app;
		_pipeline = ((IApplicationBuilder)app).Build();
		_scopes = app.Services.GetRequiredService<IServiceScopeFactory>();
	}

	/// <summary>Builds an application: <paramref name="services"/> registers, <paramref name="configure"/> adds middleware
	/// and maps endpoints between routing and the endpoints.</summary>
	internal static WebPipeline Create(Action<IServiceCollection> services, Action<WebApplication> configure)
	{
		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
		{
			EnvironmentName = Environments.Production,
		});
		builder.Logging.ClearProviders();
		services(builder.Services);

		WebApplication app = builder.Build();
		app.UseRouting();
		configure(app);
		app.UseEndpoints(static _ => { });
		return new WebPipeline(app);
	}

	/// <summary>Runs one request; the response body is discarded.</summary>
	internal async Task<int> SendAsync(string method, string path, byte[]? body = null)
	{
		DefaultHttpContext context = NewContext(method, path, body, Stream.Null);
		await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
		context.RequestServices = scope.ServiceProvider;
		await _pipeline(context).ConfigureAwait(false);
		return context.Response.StatusCode;
	}

	/// <summary>Runs one request and describes the response: status, content type, headers the comparison reads, body.</summary>
	internal async Task<string> DescribeAsync(string method, string path, byte[]? body = null)
	{
		using var responseBody = new MemoryStream();
		DefaultHttpContext context = NewContext(method, path, body, responseBody);
		await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
		context.RequestServices = scope.ServiceProvider;
		await _pipeline(context).ConfigureAwait(false);
		return $"{context.Response.StatusCode} type={context.Response.ContentType} location={context.Response.Headers.Location} " +
			$"body={Encoding.UTF8.GetString(responseBody.ToArray())}";
	}

	private static DefaultHttpContext NewContext(string method, string path, byte[]? body, Stream responseBody)
	{
		var context = new DefaultHttpContext();
		context.Request.Method = method;
		context.Request.Scheme = "http";
		context.Request.Host = new HostString("localhost");
		context.Request.Path = path;
		context.Request.Headers.Accept = "application/json";
		if (body is not null)
		{
			context.Request.Body = new MemoryStream(body, writable: false);
			context.Request.ContentType = "application/json";
			context.Request.ContentLength = body.Length;

			// What the server says of a request with a body: minimal APIs read one only then.
			context.Features.Set<IHttpRequestBodyDetectionFeature>(BodyDetection.Instance);
		}

		context.Response.Body = responseBody;
		return context;
	}

	public ValueTask DisposeAsync() => _app.DisposeAsync();

	private sealed class BodyDetection : IHttpRequestBodyDetectionFeature
	{
		internal static readonly BodyDetection Instance = new();

		public bool CanHaveBody => true;
	}
}
