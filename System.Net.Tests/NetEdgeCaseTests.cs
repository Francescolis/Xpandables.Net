using System.Collections;
using System.Results;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

namespace System.Net.Tests;

public sealed class NetEdgeCaseTests
{
	[Fact] // the service is resolved on the first access to Value, not when the Lazy is built
	public void LazyResolved_ResolvesOnFirstAccess()
	{
		int built = 0;
		using ServiceProvider provider = new ServiceCollection()
			.AddTransient(_ => { built++; return new Counter(); })
			.BuildServiceProvider();

		var lazy = new LazyResolved<Counter>(provider);

		Assert.Equal((false, 0), (lazy.IsValueCreated, built));
		Assert.NotNull(lazy.Value);
		Assert.Equal((true, 1), (lazy.IsValueCreated, built));
	}

	[Fact]
	public void LazyResolved_MissingRegistration_ThrowsOnAccess()
	{
		using ServiceProvider provider = new ServiceCollection().BuildServiceProvider();

		var lazy = new LazyResolved<Counter>(provider);

		Assert.Throws<InvalidOperationException>(() => lazy.Value);
	}

	[Fact] // a keyed registration is not decorated: it keeps its key and its implementation
	public void Decorate_KeyedRegistration_IsLeftAlone()
	{
		var services = new ServiceCollection();
		services.AddKeyedSingleton<IGreeter, Greeter>("k");
		services.AddSingleton<IGreeter, Greeter>();

		services.XTryDecorate<IGreeter, LoudGreeter>();
		using ServiceProvider provider = services.BuildServiceProvider();

		Assert.IsType<Greeter>(provider.GetRequiredKeyedService<IGreeter>("k"));
		Assert.IsType<LoudGreeter>(Assert.Single(provider.GetServices<IGreeter>()));
	}

	[Fact] // an open generic registration cannot be replaced by a factory: refused when decorating, not at build
	public void Decorate_OpenGenericRegistration_Throws()
	{
		var services = new ServiceCollection();
		services.AddSingleton(typeof(IBox<>), typeof(Box<>));

		Assert.Throws<InvalidOperationException>(() => services.XTryDecorate(typeof(IBox<>), (inner, _) => inner));
	}

	[Fact] // an open generic decorator type cannot be constructed
	public void Decorate_OpenDecoratorType_Throws()
	{
		var services = new ServiceCollection();
		services.AddSingleton<IBox<int>, Box<int>>();

		Assert.Throws<ArgumentException>(() => services.XTryDecorate(typeof(IBox<>), typeof(LoudBox<>)));
	}

	[Fact] // the wrapped service is the container's: it is disposed with its scope
	public void Decorate_WrappedTypeRegistration_IsDisposedByTheContainer()
	{
		var services = new ServiceCollection();
		services.AddScoped<IGreeter, DisposableGreeter>();
		services.XTryDecorate<IGreeter, LoudGreeter>();
		using ServiceProvider provider = services.BuildServiceProvider();

		DisposableGreeter inner;
		using (IServiceScope scope = provider.CreateScope())
		{
			var decorator = Assert.IsType<LoudGreeter>(scope.ServiceProvider.GetRequiredService<IGreeter>());
			inner = Assert.IsType<DisposableGreeter>(decorator.Inner);
			Assert.Equal("HI", decorator.Greet());
		}

		Assert.True(inner.Disposed);
	}

	[Fact] // two decorators: the second wraps the first, which wraps the original
	public void Decorate_Twice_WrapsInRegistrationOrder()
	{
		var services = new ServiceCollection();
		services.AddSingleton<IGreeter, Greeter>();
		services.XTryDecorate<IGreeter, LoudGreeter>();
		services.XTryDecorate<IGreeter>(inner => new LoudGreeter(inner));
		using ServiceProvider provider = services.BuildServiceProvider();

		var outer = Assert.IsType<LoudGreeter>(provider.GetRequiredService<IGreeter>());
		var middle = Assert.IsType<LoudGreeter>(outer.Inner);
		Assert.IsType<Greeter>(middle.Inner);
		Assert.Same(outer, provider.GetRequiredService<IGreeter>());
	}

	[Fact] // any sequence of entries serializes, not only an ElementCollection
	public void ToJsonString_AnyEntrySequence_SerializesLikeACollection()
	{
		ElementEntry[] entries = [new("a", "1"), new("b", new Microsoft.Extensions.Primitives.StringValues(["2", "3"]))];

		Assert.Equal(ElementCollection.With(entries).ToJsonString(), entries.ToJsonString());
	}

	[Fact] // a converted result owns its collections: changing one does not change the other
	public void ToResult_CopiesTheCollections()
	{
		Result failure = Result.Failure().WithError("k", "e").WithHeader("h", "v").WithExtension("x", "y");

		Result<int> converted = failure.ToResult<int>();
		converted.WithError("k2", "e2").WithHeader("h2", "v2").WithExtension("x2", "y2");

		Assert.Equal((1, 1, 1), (failure.Errors.Count, failure.Headers.Count, failure.Extensions.Count));
		Assert.Equal((2, 2, 2), (converted.Errors.Count, converted.Headers.Count, converted.Extensions.Count));
	}

	[Fact] // a failure read back from JSON keeps its status, texts, location, headers and extensions
	public void Result_JsonRoundTrip_KeepsEveryProperty()
	{
		Result failure = Result.Failure(HttpStatusCode.NotFound)
			.WithTitle("Missing")
			.WithDetail("No order 7")
			.WithLocation(new Uri("https://example.test/orders/7"))
			.WithError("id", "unknown")
			.WithHeader("h", "v")
			.WithExtension("x", "y");

		Result back = JsonSerializer.Deserialize(JsonSerializer.Serialize(failure, ResultJsonContext.Default.Result), ResultJsonContext.Default.Result)!;

		Assert.Equal(failure, back);
	}

	[Fact]
	public void ResultOfT_JsonRoundTrip_KeepsEveryProperty()
	{
		Result<string> created = Result.Success("seven", HttpStatusCode.Created);
		created.WithLocation(new Uri("https://example.test/orders/7")).WithHeader("h", "v");

		Result<string> back = JsonSerializer.Deserialize(JsonSerializer.Serialize(created, ResultJsonContext.Default.ResultString), ResultJsonContext.Default.ResultString)!;

		Assert.Equal(created, back);
	}

	[Fact] // equality is symmetric: a Result and a Result<TValue> are never equal
	public void Equals_ResultAndResultOfT_IsSymmetric()
	{
		Result plain = Result.Success();
		Result<string> typed = Result.Success<string>(null);

		Assert.False(plain.Equals((object)typed));
		Assert.False(typed.Equals((object)plain));
		Assert.False(plain.Equals(typed));
		Assert.False(plain == typed);
	}

	[Fact] // HttpHeaders does not store a header without a value: this pins the observable result (ToElementCollection also skips one)
	public void ToElementCollection_EmptyHeader_IsSkipped()
	{
		using var response = new HttpResponseMessage();
		response.Headers.TryAddWithoutValidation("X-Empty", Array.Empty<string>());
		response.Headers.TryAddWithoutValidation("X-One", "1");

		ElementCollection headers = response.Headers.ToElementCollection();

		Assert.Equal(["X-One"], headers.Select(entry => entry.Key));
	}

	[Fact] // == and Equals agree: a value never set equals the default value
	public void Equality_OperatorAndEquals_Agree()
	{
		Result<int> created = Result.Failure<int>();
		Result<int> converted = Result.Failure().ToResult<int>();

		Assert.True(created.Equals(converted));
		Assert.True(created == converted);
	}

	[Fact]
	public void ResultOfInt_JsonRoundTrip_EqualsThroughTheOperator()
	{
		Result<int> failure = Result.Failure<int>(HttpStatusCode.NotFound);

		Result<int> back = JsonSerializer.Deserialize(JsonSerializer.Serialize(failure, ResultJsonContext.Default.ResultInt32), ResultJsonContext.Default.ResultInt32)!;

		Assert.True(failure == back);
	}

	[Fact]
	public void LazyResolved_NullProvider_Throws() =>
		Assert.Throws<ArgumentNullException>(() => new LazyResolved<Counter>(null!));

	[Fact] // a closed generic registered only as an open generic cannot be decorated: refused, not silently skipped
	public void Decorate_ClosedTypeOfAnOpenRegistration_Throws()
	{
		var services = new ServiceCollection();
		services.AddSingleton(typeof(IBox<>), typeof(Box<>));

		Assert.Throws<InvalidOperationException>(() => services.XTryDecorate<IBox<int>>(inner => inner));
	}

	[Fact] // a decorator type that does not implement the service is refused when decorating
	public void Decorate_DecoratorOfAnotherService_ThrowsWhenDecorating()
	{
		var services = new ServiceCollection();
		services.AddSingleton<IGreeter, Greeter>();

		Assert.Throws<ArgumentException>(() => services.XTryDecorate(typeof(IGreeter), typeof(Box<int>)));
		using ServiceProvider provider = services.BuildServiceProvider();
		Assert.IsType<Greeter>(provider.GetRequiredService<IGreeter>());
	}

	[Fact] // a decorator type without a constructor taking the service is refused when decorating
	public void Decorate_DecoratorWithoutAFittingConstructor_ThrowsWhenDecorating()
	{
		var services = new ServiceCollection();
		services.AddSingleton<IGreeter, Greeter>();

		Assert.Throws<InvalidOperationException>(() => services.XTryDecorate(typeof(IGreeter), typeof(Greeter)));
	}

	[Fact] // an instance registration stays the caller's: the container does not dispose it
	public void Decorate_InstanceRegistration_IsNotDisposedByTheContainer()
	{
		var instance = new DisposableGreeter();
		var services = new ServiceCollection();
		services.AddSingleton<IGreeter>(instance);
		services.XTryDecorate<IGreeter, LoudGreeter>();

		using (ServiceProvider provider = services.BuildServiceProvider())
		{
			Assert.Same(instance, Assert.IsType<LoudGreeter>(provider.GetRequiredService<IGreeter>()).Inner);
		}

		Assert.False(instance.Disposed);
	}

	[Fact] // a factory registration is wrapped, and its instance is the container's
	public void Decorate_FactoryRegistration_IsWrappedAndDisposed()
	{
		var services = new ServiceCollection();
		services.AddScoped<IGreeter>(_ => new DisposableGreeter());
		services.XTryDecorate<IGreeter, LoudGreeter>();
		using ServiceProvider provider = services.BuildServiceProvider();

		DisposableGreeter inner;
		using (IServiceScope scope = provider.CreateScope())
		{
			inner = Assert.IsType<DisposableGreeter>(Assert.IsType<LoudGreeter>(scope.ServiceProvider.GetRequiredService<IGreeter>()).Inner);
		}

		Assert.True(inner.Disposed);
	}

	[Fact] // a transient original gives a new wrapped service on every resolution
	public void Decorate_TransientRegistration_GivesANewInnerEachTime()
	{
		var services = new ServiceCollection();
		services.AddTransient<IGreeter, Greeter>();
		services.XTryDecorate<IGreeter, LoudGreeter>();
		using ServiceProvider provider = services.BuildServiceProvider();

		var first = Assert.IsType<LoudGreeter>(provider.GetRequiredService<IGreeter>());
		var second = Assert.IsType<LoudGreeter>(provider.GetRequiredService<IGreeter>());

		Assert.NotSame(first.Inner, second.Inner);
	}

	[Fact] // several registrations: each is wrapped, in registration order
	public void Decorate_SeveralRegistrations_WrapsEachInOrder()
	{
		var services = new ServiceCollection();
		services.AddSingleton<IGreeter, Greeter>();
		services.AddSingleton<IGreeter, DisposableGreeter>();
		services.XTryDecorate<IGreeter, LoudGreeter>();
		using ServiceProvider provider = services.BuildServiceProvider();

		IGreeter[] all = [.. provider.GetServices<IGreeter>()];

		Assert.Equal(2, all.Length);
		Assert.IsType<Greeter>(Assert.IsType<LoudGreeter>(all[0]).Inner);
		Assert.IsType<DisposableGreeter>(Assert.IsType<LoudGreeter>(all[1]).Inner);
	}

	[Fact] // every character is drawn with the same probability
	public void LookupCharacters_HaveNoDuplicate() =>
		Assert.Equal(TextGenerator.LookupCharacters.Length, TextGenerator.LookupCharacters.Distinct().Count());
}

public sealed class Counter;

public interface IGreeter
{
	string Greet();
}

public sealed class Greeter : IGreeter
{
	public string Greet() => "hi";
}

public sealed class DisposableGreeter : IGreeter, IDisposable
{
	public bool Disposed { get; private set; }

	public string Greet() => "hi";

	public void Dispose() => Disposed = true;
}

public sealed class LoudGreeter(IGreeter inner) : IGreeter
{
	public IGreeter Inner => inner;

	public string Greet() => inner.Greet().ToUpperInvariant();
}

#pragma warning disable CA1040 // marker interface for the decorator tests
public interface IBox<T>;
#pragma warning restore CA1040

public sealed class Box<T> : IBox<T>;

public sealed class LoudBox<T>(IBox<T> inner) : IBox<T>
{
	public IBox<T> Inner => inner;
}
