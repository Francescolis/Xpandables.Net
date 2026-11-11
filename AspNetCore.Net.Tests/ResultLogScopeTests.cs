namespace AspNetCore.Net.Tests;

using System.Collections.Concurrent;
using System.Net;
using System.Results;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>H4: a failure written by the result middleware or filter is logged in a scope carrying the request's
/// correlation id.</summary>
public sealed class ResultLogScopeTests
{
	private sealed class ScopeCapture : ILoggerProvider, ISupportExternalScope
	{
		private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

		public ConcurrentQueue<Dictionary<string, object?>> Scopes { get; } = new();

		public ILogger CreateLogger(string categoryName) => new Logger(this);

		public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

		public void Dispose()
		{
		}

		private sealed class Logger(ScopeCapture owner) : ILogger
		{
			public IDisposable? BeginScope<TState>(TState state) where TState : notnull => owner._scopes.Push(state);

			public bool IsEnabled(LogLevel logLevel) => true;

			public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
			{
				var scope = new Dictionary<string, object?>(StringComparer.Ordinal);
				owner._scopes.ForEachScope(static (value, values) =>
				{
					if (value is IEnumerable<KeyValuePair<string, object?>> pairs)
					{
						foreach (KeyValuePair<string, object?> pair in pairs)
						{
							values[pair.Key] = pair.Value;
						}
					}
				}, scope);
				owner.Scopes.Enqueue(scope);
			}
		}
	}

	private static DefaultHttpContext Context(ScopeCapture capture)
	{
		DefaultHttpContext context = new()
		{
			RequestServices = new ServiceCollection()
				.AddLogging(logging => logging.AddProvider(capture))
				.AddSingleton<ICorrelationContextAccessor, AsyncLocalCorrelationContextAccessor>()
				.AddSingleton<IWebHostEnvironment>(new AspNetCoreCorrectnessTests.TestEnvironment("Production"))
				.BuildServiceProvider(),
		};
		context.Response.Body = new MemoryStream();
		return context;
	}

	private static IDisposable Correlate(HttpContext context, string correlationId) =>
		context.RequestServices.GetRequiredService<ICorrelationContextAccessor>()
			.BeginScope(new CorrelationContext { CorrelationId = correlationId });

	[Fact]
	public async Task UnhandledException_IsLoggedUnderTheRequestsCorrelationId()
	{
		var capture = new ScopeCapture();
		DefaultHttpContext context = Context(capture);
		ResultMiddleware sut = ActivatorUtilities.CreateInstance<ResultMiddleware>(context.RequestServices);

		using (Correlate(context, "corr-http"))
		{
			await sut.InvokeAsync(context, _ => throw new InvalidOperationException("boom"));
		}

		Assert.Contains(capture.Scopes, scope => Equals(scope.GetValueOrDefault("CorrelationId"), "corr-http"));
	}

	[Fact]
	public async Task FailureResult_IsLoggedUnderTheRequestsCorrelationId()
	{
		var capture = new ScopeCapture();
		DefaultHttpContext context = Context(capture);
		ResultEndpointFilter sut = ActivatorUtilities.CreateInstance<ResultEndpointFilter>(context.RequestServices);

		using (Correlate(context, "corr-filter"))
		{
			_ = await sut.InvokeAsync(
				new DefaultEndpointFilterInvocationContext(context),
				_ => ValueTask.FromResult<object?>(Result.Failure(HttpStatusCode.Conflict)));
		}

		Assert.Contains(capture.Scopes, scope => Equals(scope.GetValueOrDefault("CorrelationId"), "corr-filter"));
	}

	[Fact]
	public async Task WithoutACorrelation_NoScopeIsOpened()
	{
		var capture = new ScopeCapture();
		DefaultHttpContext context = Context(capture);
		ResultMiddleware sut = ActivatorUtilities.CreateInstance<ResultMiddleware>(context.RequestServices);

		await sut.InvokeAsync(context, _ => throw new InvalidOperationException("boom"));

		Assert.NotEmpty(capture.Scopes);
		Assert.All(capture.Scopes, scope => Assert.False(scope.ContainsKey("CorrelationId")));
	}
}
