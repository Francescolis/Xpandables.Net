using System.Net;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

namespace System.Net.Tests;

/// <summary>Explicit registrations win over defaults, and decoration keeps an enumerable registration single.</summary>
public sealed class NetRegistrationTests
{
	[Fact]
	public void ExplicitJsonContext_WinsOverTheDefault_InEitherOrder()
	{
		using ServiceProvider after = new ServiceCollection()
			.AddSingleton(new JsonSerializerOptions { TypeInfoResolver = Text.Json.Serialization.Metadata.JsonTypeInfoResolver.Combine() })
			.AddXJsonSerializerContext()
			.AddXJsonSerializerContext<CustomJsonContext>()
			.BuildServiceProvider();
		using ServiceProvider before = new ServiceCollection()
			.AddXJsonSerializerContext<CustomJsonContext>()
			.AddXJsonSerializerContext()
			.BuildServiceProvider();

		Assert.IsType<CustomJsonContext>(after.GetRequiredService<IJsonSerializerContext>());
		Assert.IsType<CustomJsonContext>(before.GetRequiredService<IJsonSerializerContext>());
	}

	[Fact]
	public void DefaultJsonContext_WithoutOptions_SaysWhatToRegister()
	{
		using ServiceProvider provider = new ServiceCollection().AddXJsonSerializerContext().BuildServiceProvider();

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(provider.GetRequiredService<IJsonSerializerContext>);
		Assert.Contains("JsonSerializerOptions", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void ExplicitCacheTypeResolver_ReplacesAnEarlierOne_AndStaysSingle()
	{
		var services = new ServiceCollection();
		services.AddSingleton<ICacheTypeResolver>(new CacheTypeResolver(new Dictionary<string, Type>()));
		services.AddXCacheTypeResolver<CustomCacheTypeResolver>();
		services.AddXCacheTypeResolver(typeof(CustomCacheTypeResolver));

		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(ICacheTypeResolver));
		using ServiceProvider provider = services.BuildServiceProvider();
		Assert.IsType<CustomCacheTypeResolver>(provider.GetRequiredService<ICacheTypeResolver>());
	}

	[Fact]
	public void ExplicitStatusCodeExtension_WinsOverTheDefault_InEitherOrder()
	{
		using ServiceProvider after = new ServiceCollection()
			.AddXHttpStatusCodeExtension()
			.AddXHttpStatusCodeExtension<CustomStatusCodeExtension>()
			.BuildServiceProvider();
		using ServiceProvider before = new ServiceCollection()
			.AddXHttpStatusCodeExtension<CustomStatusCodeExtension>()
			.AddXHttpStatusCodeExtension()
			.BuildServiceProvider();

		Assert.IsType<CustomStatusCodeExtension>(after.GetRequiredService<IHttpStatusCodeExtension>());
		Assert.IsType<CustomStatusCodeExtension>(before.GetRequiredService<IHttpStatusCodeExtension>());
	}

	[Fact]
	public void XTryAddEnumerable_AfterADecoration_DoesNotAddTheDecoratedImplementationAgain()
	{
		var services = new ServiceCollection();
		services.XTryAddEnumerable(ServiceDescriptor.Transient<IGreeter, Hello>());
		services.XTryDecorate<IGreeter, Loud>();

		services.XTryAddEnumerable(ServiceDescriptor.Transient<IGreeter, Hello>());
		services.XTryAddEnumerable(ServiceDescriptor.Transient<IGreeter, Bye>());

		using ServiceProvider provider = services.BuildServiceProvider();
		Assert.Equal(["HELLO", "bye"], provider.GetServices<IGreeter>().Select(greeter => greeter.Greet()));
	}

	[Fact]
	public void XTryDecorateKeyed_DecoratesTheKeyedService_Only()
	{
		var services = new ServiceCollection();
		services.AddKeyedTransient<IGreeter, Hello>("loud");
		services.AddTransient<IGreeter, Hello>();

		services.XTryDecorateKeyed<IGreeter, Loud>("loud");

		using ServiceProvider provider = services.BuildServiceProvider();
		Assert.Equal("HELLO", provider.GetRequiredKeyedService<IGreeter>("loud").Greet());
		Assert.Equal("hello", provider.GetRequiredService<IGreeter>().Greet());
	}

	[Fact]
	public void XTryDecorateKeyed_WithADelegate_AndAnUnknownKey()
	{
		var services = new ServiceCollection();
		services.AddKeyedSingleton<IGreeter>("k", new Hello());

		services.XTryDecorateKeyed<IGreeter>("k", (inner, _) => new Loud(inner));
		services.XTryDecorateKeyed<IGreeter>("unknown", (inner, _) => new Loud(inner));

		using ServiceProvider provider = services.BuildServiceProvider();
		Assert.Equal("HELLO", provider.GetRequiredKeyedService<IGreeter>("k").Greet());
		Assert.Null(provider.GetKeyedService<IGreeter>("unknown"));
	}

	public interface IGreeter
	{
		string Greet();
	}

	public sealed class Hello : IGreeter
	{
		public string Greet() => "hello";
	}

	public sealed class Bye : IGreeter
	{
		public string Greet() => "bye";
	}

	public sealed class Loud(IGreeter inner) : IGreeter
	{
		public string Greet() => inner.Greet().ToUpperInvariant();
	}

	public sealed class CustomJsonContext : IJsonSerializerContext
	{
		public JsonSerializerOptions SerializerOptions { get; } = new();

		public Text.Json.Serialization.Metadata.JsonTypeInfo ResolveJsonTypeInfo(Type type) => throw new NotSupportedException();
	}

	public sealed class CustomCacheTypeResolver : ICacheTypeResolver
	{
		public Type Resolve(string typeName) => typeof(object);

		public Type? TryResolve(string typeName) => null;
	}

	public sealed class CustomStatusCodeExtension : IHttpStatusCodeExtension
	{
		public string GetDetail(HttpStatusCode httpStatusCode) => "detail";

		public string GetTitle(HttpStatusCode httpStatusCode) => "title";

		public Exception GetException(HttpStatusCode httpStatusCode, string message, Exception? innerException = null) =>
			new InvalidOperationException(message, innerException);
	}
}
