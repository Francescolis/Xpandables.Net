namespace AspNetCore.Net.Tests;

using System.Reflection;
using System.Results;
using System.Text.Json;

using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

public sealed class ServiceCollectionExtensionsTests
{
	[Fact]
	public void AddXJsonSerializerOptions_ThrowsArgumentNullException_WhenServicesIsNull()
	{
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
			((IServiceCollection)null!).AddXJsonSerializerOptions());
		Assert.Equal("services", exception.ParamName);
	}

	[Fact]
	public void AddXJsonSerializerOptions_RegistersJsonSerializerOptions()
	{
		var services = new ServiceCollection();

		services.ConfigureHttpJsonOptions(_ => { });
		services.AddXJsonSerializerOptions();
		ServiceProvider provider = services.BuildServiceProvider();

		JsonSerializerOptions? options = provider.GetService<JsonSerializerOptions>();
		Assert.NotNull(options);
	}

	[Fact]
	public void AddXJsonSerializerOptions_WithConfigureAction_AppliesOptions()
	{
		var services = new ServiceCollection();

		services.AddXJsonSerializerOptions(options =>
			options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower);
		ServiceProvider provider = services.BuildServiceProvider();

		JsonSerializerOptions options = provider.GetRequiredService<JsonSerializerOptions>();
		Assert.Same(JsonNamingPolicy.SnakeCaseLower, options.PropertyNamingPolicy);
	}

	[Fact] // A1: the library's own contracts are serializable under AOT without the app listing them
	public void AddXJsonSerializerOptions_InsertsTheLibraryContexts_AndRegistersTheSerializerContext()
	{
		var services = new ServiceCollection();
		services.AddXJsonSerializerOptions();
		using ServiceProvider provider = services.BuildServiceProvider();

		JsonSerializerOptions options = provider.GetRequiredService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions;

		Assert.DoesNotContain(options.TypeInfoResolverChain, static resolver => resolver.GetType().Name == "ResultJsonContext");
		Assert.Contains(System.Collections.ElementCollectionContext.Default, options.TypeInfoResolverChain);
		Assert.Contains(System.Collections.ElementEntryContext.Default, options.TypeInfoResolverChain);
		Assert.Same(options, provider.GetRequiredService<IJsonSerializerContext>().SerializerOptions);
		Assert.Same(options, provider.GetRequiredService<JsonSerializerOptions>());
	}

	[Fact] // A1: the generated registration replaces the assembly scan; the container builds the route
	public void AddXMinimalEndpointRoutesGenerated_RegistersTheRoutes_WithConstructorInjection()
	{
		var services = new ServiceCollection();
		services.AddSingleton<RouteDependency>();

		services.AddXMinimalEndpointRoutesGenerated();
		using ServiceProvider provider = services.BuildServiceProvider();

		Assert.Contains(provider.GetServices<IMinimalEndpointRoute>(), route => route is GeneratedRegistrationRoute);
	}

	[Fact] // final review: the unwrapped metadata declared text/plain, so the writer stopped adding charset=utf-8
	public async Task WithXResultSupport_StringValue_IsWrittenAsUtf8Text()
	{
		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
		using WebApplication app = builder.Build();
		app.MapGet("/text", () => Result.Success("été")).WithXResultSupport();
		RouteEndpoint endpoint = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
			.OfType<RouteEndpoint>().Single(endpoint => endpoint.RoutePattern.RawText == "/text");
		DefaultHttpContext context = new() { RequestServices = app.Services };
		context.Response.Body = new MemoryStream();
		context.SetEndpoint(endpoint);

		await endpoint.RequestDelegate!(context);

		Assert.Equal("text/plain; charset=utf-8", context.Response.ContentType);
	}

	[Fact] // final review: a declared non-JSON type and the description were replaced
	public void WithXResultSupport_KeepsADeclaredTextTypeAndTheDescription()
	{
		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
		using WebApplication app = builder.Build();
		app.MapGet("/html", () => Result.Success("<p/>"))
			.WithXResultSupport()
			.WithMetadata(new ProducesResponseTypeMetadata(StatusCodes.Status200OK, typeof(Result<string>), ["text/html"]) { Description = "A fragment." });

		IProducesResponseTypeMetadata[] produced = [.. ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
			.Single(endpoint => endpoint is RouteEndpoint { RoutePattern.RawText: "/html" })
			.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>()];

		Assert.Contains(produced, metadata => metadata.Type == typeof(string)
			&& metadata.ContentTypes.SequenceEqual(["text/html"])
			&& metadata.Description == "A fragment.");
	}

	[Fact] // A2: the inferred metadata described Result<T>'s members as the response body
	public void WithXResultSupport_DescribesTheValueNotTheResult()
	{
		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
		using WebApplication app = builder.Build();
		app.MapGet("/number", () => Result.Success(42)).WithXResultSupport();
		app.MapGet("/text", () => Result.Success("hello")).WithXResultSupport();
		app.MapGet("/nothing", () => Result.Success()).WithXResultSupport();

		Endpoint[] endpoints = [.. ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)];
		IProducesResponseTypeMetadata Produced(string route) => Assert.Single(
			endpoints.Single(endpoint => endpoint is RouteEndpoint { RoutePattern.RawText: { } raw } && raw == route)
				.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>(),
			metadata => metadata.StatusCode == StatusCodes.Status200OK);

		Assert.Equal(typeof(int), Produced("/number").Type);
		Assert.Contains("application/json", Produced("/number").ContentTypes);
		Assert.Equal(typeof(string), Produced("/text").Type);
		Assert.Equal(["text/plain"], Produced("/text").ContentTypes);
		Assert.Null(Produced("/nothing").Type);
	}

	[Fact] // final review: the route was resolved but never mapped in a test; a second call mapped every route twice
	public void AddXMinimalEndpointRoutesGenerated_CalledTwice_MapsEachRouteOnce()
	{
		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
		builder.Services.AddSingleton<RouteDependency>();
		builder.Services.AddXMinimalEndpointRoutesGenerated().AddXMinimalEndpointRoutesGenerated();
		using WebApplication app = builder.Build();

		app.UseXMinimalEndpointRoutes();

		Endpoint endpoint = Assert.Single(((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints),
			endpoint => endpoint is RouteEndpoint { RoutePattern.RawText: "/generated" });
		Assert.NotNull(endpoint);
	}

	[Fact] // test hygiene review: a route deriving from the abstract base is registered and mapped too
	public void AddXMinimalEndpointRoutesGenerated_RouteDerivedFromTheBase_IsMapped()
	{
		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
		builder.Services.AddSingleton<RouteDependency>();
		builder.Services.AddXMinimalEndpointRoutesGenerated();
		using WebApplication app = builder.Build();

		app.UseXMinimalEndpointRoutes();

		Assert.Single(((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints),
			endpoint => endpoint is RouteEndpoint { RoutePattern.RawText: "/derived" });
	}
	[Fact]
	public void AddXLazyResolved_ThrowsArgumentNullException_WhenServicesIsNull()
	{
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
			((IServiceCollection)null!).AddXLazyResolved());
		Assert.Equal("services", exception.ParamName);
	}

	[Fact]
	public void AddXLazyResolved_RegistersLazyOpenGeneric()
	{
		var services = new ServiceCollection();

		services.AddSingleton("test-value");
		services.AddXLazyResolved();
		ServiceProvider provider = services.BuildServiceProvider();

		Lazy<string>? lazy = provider.GetService<Lazy<string>>();
		Assert.NotNull(lazy);
		Assert.Equal("test-value", lazy.Value);
	}

	[Fact]
	public void AddXEventContextMiddleware_ThrowsArgumentNullException_WhenServicesIsNull()
	{
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
			((IServiceCollection)null!).AddXEventContextMiddleware());
		Assert.Equal("services", exception.ParamName);
	}

	[Fact]
	public void AddXEventContextMiddleware_RegistersMiddleware()
	{
		var services = new ServiceCollection();
		services.AddSingleton<ICorrelationContextAccessor>(new TestCorrelationContextAccessor());
		services.AddSingleton<IOptionsMonitor<EventContextOptions>>(new TestOptionsMonitor<EventContextOptions>(new EventContextOptions()));
		services.AddXEventContextMiddleware();
		ServiceProvider provider = services.BuildServiceProvider();

		EventContextMiddleware? middleware = provider.GetService<EventContextMiddleware>();
		Assert.NotNull(middleware);
	}

	[Fact]
	public void AddXEventContextMiddleware_Generic_ThrowsArgumentNullException_WhenServicesIsNull()
	{
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
			((IServiceCollection)null!).AddXEventContextMiddleware<TestEventContextMiddleware>());
		Assert.Equal("services", exception.ParamName);
	}

	[Fact]
	public void AddXEventContextMiddleware_Generic_RegistersCustomMiddleware()
	{
		var services = new ServiceCollection();

		services.AddXEventContextMiddleware<TestEventContextMiddleware>();
		ServiceProvider provider = services.BuildServiceProvider();

		TestEventContextMiddleware? middleware = provider.GetService<TestEventContextMiddleware>();
		Assert.NotNull(middleware);
	}

	[Fact]
	public void AddXResultMiddleware_ThrowsArgumentNullException_WhenServicesIsNull()
	{
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
			((IServiceCollection)null!).AddXResultMiddleware());
		Assert.Equal("services", exception.ParamName);
	}

	[Fact]
	public void AddXResultMiddleware_RegistersResultMiddleware()
	{
		var services = new ServiceCollection();

		services.AddXResultMiddleware();
		services.AddSingleton<ILoggerFactory>(new TestLoggerFactory());
		services.AddSingleton<IProblemDetailsService>(new TestProblemDetailsService());
		ServiceProvider provider = services.BuildServiceProvider();

		ResultMiddleware? middleware = provider.GetService<ResultMiddleware>();
		Assert.NotNull(middleware);
	}

	[Fact]
	public void AddXResultHeaderWriter_ThrowsArgumentNullException_WhenServicesIsNull()
	{
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
			((IServiceCollection)null!).AddXResultHeaderWriter());
		Assert.Equal("services", exception.ParamName);
	}

	[Fact]
	public void AddXResultHeaderWriter_RegistersIResultHeaderWriter()
	{
		var services = new ServiceCollection();

		services.AddXResultHeaderWriter();
		ServiceProvider provider = services.BuildServiceProvider();

		IResultHeaderWriter? writer = provider.GetService<IResultHeaderWriter>();
		Assert.NotNull(writer);
		Assert.IsType<ResultHeaderWriter>(writer);
	}

	[Fact]
	public void AddXResultHeaderWriter_Generic_ThrowsArgumentNullException_WhenServicesIsNull()
	{
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
			((IServiceCollection)null!).AddXResultHeaderWriter<TestHeaderWriter>());
		Assert.Equal("services", exception.ParamName);
	}

	[Fact]
	public void AddXResultHeaderWriter_Generic_RegistersCustomWriter()
	{
		var services = new ServiceCollection();

		services.AddXResultHeaderWriter<TestHeaderWriter>();
		ServiceProvider provider = services.BuildServiceProvider();

		IResultHeaderWriter writer = provider.GetRequiredService<IResultHeaderWriter>();
		Assert.IsType<TestHeaderWriter>(writer);
	}

	[Fact]
	public void AddXResultProblemDetails_RegistersService()
	{
		var services = new ServiceCollection();

		services.Configure<ProblemDetailsOptions>(_ => { });
		services.AddXResultProblemDetails();
		ServiceProvider provider = services.BuildServiceProvider();

		IProblemDetailsService? service = provider.GetService<IProblemDetailsService>();
		Assert.NotNull(service);
		Assert.IsType<ResultProblemDetailsService>(service);
	}

	[Fact]
	public void AddXResultEndpointValidator_RegistersAllDependencies()
	{
		var services = new ServiceCollection();

		services.AddXResultEndpointValidator();
		ServiceProvider provider = services.BuildServiceProvider();

		Assert.NotNull(provider.GetService<IResultEndpointValidator>());
		Assert.NotNull(provider.GetService<IResultHeaderWriter>());
	}

	[Fact]
	public void UseXResultMiddleware_ThrowsArgumentNullException_WhenBuilderIsNull()
	{
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
			((IApplicationBuilder)null!).UseXResultMiddleware());
		Assert.Equal("builder", exception.ParamName);
	}

	[Fact]
	public void UseXResultMiddleware_ThrowsInvalidOperationException_WhenMiddlewareNotRegistered()
	{
		WebApplicationBuilder builder = WebApplication.CreateBuilder(new string[0]);
		WebApplication app = builder.Build();

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
			app.UseXResultMiddleware());

		Assert.Contains("ResultMiddleware is not registered", exception.Message);
	}

	[Fact]
	public void UseXEventContextMiddleware_ThrowsArgumentNullException_WhenAppIsNull()
	{
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
			((WebApplication)null!).UseXEventContextMiddleware());
		Assert.Equal("app", exception.ParamName);
	}

	[Fact]
	public void UseXEventContextMiddleware_ThrowsInvalidOperationException_WhenMiddlewareNotRegistered()
	{
		WebApplicationBuilder builder = WebApplication.CreateBuilder(new string[0]);
		WebApplication app = builder.Build();

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
			app.UseXEventContextMiddleware());

		Assert.Contains("EventContextMiddleware is not registered", exception.Message);
	}

	[Fact]
	public void UseXMinimalEndpointRoutes_ThrowsArgumentNullException_WhenAppIsNull()
	{
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
			((WebApplication)null!).UseXMinimalEndpointRoutes());
		Assert.Equal("application", exception.ParamName);
	}

	private sealed class TestEventContextMiddleware : IMiddleware
	{
		public Task InvokeAsync(HttpContext context, RequestDelegate next) => next(context);
	}

	private sealed class TestHeaderWriter : IResultHeaderWriter
	{
		public Task WriteAsync(HttpContext context, Result result) => Task.CompletedTask;
	}

	private sealed class TestCorrelationContextAccessor : ICorrelationContextAccessor
	{
		public CorrelationContext Current => new() { CorrelationId = "test", CausationId = "test-cause" };
	}

	private sealed class TestOptionsMonitor<T> : IOptionsMonitor<T>
	{
		private readonly T _value;
		public TestOptionsMonitor(T value) => _value = value;
		public T CurrentValue => _value;
		public T Get(string? name) => _value;
		public IDisposable? OnChange(Action<T, string?> listener) => null;
	}

	private sealed class TestLoggerFactory : ILoggerFactory
	{
		public void AddProvider(ILoggerProvider provider) { }
		public ILogger CreateLogger(string categoryName) => new TestLogger();
		public void Dispose() { }
	}

	private sealed class TestLogger : ILogger
	{
		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
		public bool IsEnabled(LogLevel logLevel) => false;
		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) { }
	}

	private sealed class TestProblemDetailsService : IProblemDetailsService
	{
		public ValueTask WriteAsync(ProblemDetailsContext context) => ValueTask.CompletedTask;
		public ValueTask<bool> TryWriteAsync(ProblemDetailsContext context) => new(true);
	}
}

public sealed class RouteDependency;

/// <summary>A route deriving from <see cref="MinimalEndpointRoute"/>: registered by the generated AddXMinimalEndpointRoutesGenerated.</summary>
public sealed class DerivedBaseRoute : MinimalEndpointRoute
{
	public override void AddRoutes(IEndpointRouteBuilder app) => app.MapGet("/derived", () => "derived");
}

/// <summary>A route with a constructor dependency: registered by the generated AddXMinimalEndpointRoutesGenerated.</summary>
public sealed class GeneratedRegistrationRoute(RouteDependency dependency) : IMinimalEndpointRoute
{
	public void AddRoutes(IEndpointRouteBuilder app)
	{
		ArgumentNullException.ThrowIfNull(dependency);
		app.MapGet("/generated", () => "generated");
	}
}
