namespace AspNetCore.Net.Tests;

using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

/// <summary>
/// The stateless defaults are singletons; what the application registers keeps the lifetime it is registered with.
/// </summary>
public sealed class RegistrationLifetimeTests
{
	[Fact]
	public void DefaultHeaderWriter_IsASingleton_ACustomOneKeepsItsLifetime()
	{
		ServiceDescriptor byDefault = Assert.Single(new ServiceCollection().AddXResultHeaderWriter(), IsHeaderWriter);
		ServiceDescriptor withValidator = Assert.Single(new ServiceCollection().AddXResultEndpointValidator(), IsHeaderWriter);
		ServiceDescriptor custom = Assert.Single(
			new ServiceCollection().AddXResultHeaderWriter().AddXResultHeaderWriter<CustomHeaderWriter>(), IsHeaderWriter);

		Assert.Equal(ServiceLifetime.Singleton, byDefault.Lifetime);
		Assert.Equal(ServiceLifetime.Singleton, withValidator.Lifetime);
		Assert.Equal(ServiceLifetime.Scoped, custom.Lifetime);
		Assert.Equal(typeof(CustomHeaderWriter), custom.ImplementationType);
	}

	[Fact]
	public void DefaultEventContextMiddleware_IsASingleton_ACustomOneIsTransient()
	{
		ServiceDescriptor byDefault = Assert.Single(
			new ServiceCollection().AddXEventContextMiddleware().AddXEventContextMiddleware(),
			static descriptor => descriptor.ServiceType == typeof(EventContextMiddleware));
		ServiceDescriptor custom = Assert.Single(
			new ServiceCollection().AddXEventContextMiddleware<CustomMiddleware>(),
			static descriptor => descriptor.ServiceType == typeof(CustomMiddleware));

		Assert.Equal(ServiceLifetime.Singleton, byDefault.Lifetime);
		Assert.Equal(ServiceLifetime.Transient, custom.Lifetime);
	}

	[Fact]
	public async Task OneEventContextMiddleware_ServesConcurrentRequests_EachWithItsOwnContext()
	{
		AsyncLocalCorrelationContextAccessor accessor = new();
		EventContextMiddleware middleware = new(accessor, new Monitor());

		async Task<string?> SendAsync(string correlation)
		{
			DefaultHttpContext context = new();
			context.Request.Headers["X-Correlation-Id"] = correlation;
			string? seen = null;
			await middleware.InvokeAsync(context, async _ =>
			{
				await Task.Yield();
				seen = accessor.Current.CorrelationId;
			});
			return seen;
		}

		string?[] seen = await Task.WhenAll(Enumerable.Range(0, 32).Select(index => SendAsync($"c-{index}")));

		Assert.Equal(Enumerable.Range(0, 32).Select(static index => $"c-{index}"), seen);
	}

	private static bool IsHeaderWriter(ServiceDescriptor descriptor) => descriptor.ServiceType == typeof(IResultHeaderWriter);

	private sealed class CustomHeaderWriter : IResultHeaderWriter
	{
		public Task WriteAsync(HttpContext context, System.Results.Result result) => Task.CompletedTask;
	}

	private sealed class CustomMiddleware : IMiddleware
	{
		public Task InvokeAsync(HttpContext context, RequestDelegate next) => next(context);
	}

	private sealed class Monitor : IOptionsMonitor<EventContextOptions>
	{
		public EventContextOptions CurrentValue { get; } = new();

		public EventContextOptions Get(string? name) => CurrentValue;

		public IDisposable? OnChange(Action<EventContextOptions, string?> listener) => null;
	}
}
