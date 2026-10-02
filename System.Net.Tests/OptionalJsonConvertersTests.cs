using System.Optionals;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace System.Net.Tests;

// The types below are never named as Optional<…> in source: the Optional<T> generator would otherwise register them.
public sealed record Unregistered(int Value);

public sealed record Registered(int Value);

public sealed record Twice(int Value);

public sealed record Probed(int Value);

internal static class ProbeRegistration
{
	[ModuleInitializer]
	internal static void Init() => OptionalJsonConverters.Register<Probed>();
}

/// <summary>Optional&lt;T&gt; converters come from a registry, never from reflection (System.Net re-review).</summary>
public sealed class OptionalJsonConvertersTests
{
	private static JsonConverter Create(Type valueType) =>
		new OptionalJsonConverterFactory().CreateConverter(typeof(Optional<>).MakeGenericType(valueType), new JsonSerializerOptions());

	[Fact]
	public void UnregisteredType_Throws()
	{
		NotSupportedException exception = Assert.Throws<NotSupportedException>(() => Create(typeof(Unregistered)));

		Assert.Contains("Optional<", exception.Message, StringComparison.Ordinal);
		Assert.Contains("reference Xpandables.Net in the project", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void Registered_ReturnsTheConverter()
	{
		OptionalJsonConverters.Register<Registered>();

		Assert.Equal(typeof(OptionalJsonConverter<>).MakeGenericType(typeof(Registered)), Create(typeof(Registered)).GetType());
	}

	[Fact] // deferred minor NR4: every registration of a type is the same; a second one changes nothing
	public void Register_Twice_IsHarmless()
	{
		OptionalJsonConverters.Register<Twice>();
		OptionalJsonConverters.Register<Twice>();

		Assert.IsType<OptionalJsonConverter<Twice>>(Create(typeof(Twice)));
	}

	[Fact] // final review M3: arrays and types nested in a generic type
	public void UnregisteredArrayOrNestedType_MessageWritesCSharpNames()
	{
		NotSupportedException array = Assert.Throws<NotSupportedException>(() => Create(typeof(List<Unregistered>[])));
		NotSupportedException nested = Assert.Throws<NotSupportedException>(() => Create(typeof(Outer<int>.Inner)));

		Assert.Contains("Register<List<Unregistered>[]>()", array.Message, StringComparison.Ordinal);
		Assert.DoesNotContain("`", array.Message, StringComparison.Ordinal);
		Assert.Contains("Register<OptionalJsonConvertersTests.Outer<Int32>.Inner>()", nested.Message, StringComparison.Ordinal);
		Assert.Contains(".Outer<System.Int32>.Inner>'", nested.Message, StringComparison.Ordinal);
	}

	public sealed class Outer<T>
	{
		public sealed class Inner;
	}

	[Fact] // deferred minor NR3: the message named generic types as List`1
	public void UnregisteredGenericType_MessageWritesCSharpNames()
	{
		NotSupportedException exception = Assert.Throws<NotSupportedException>(() => Create(typeof(List<Unregistered>)));

		Assert.Contains("Optional<System.Collections.Generic.List<", exception.Message, StringComparison.Ordinal);
		Assert.Contains("Register<List<Unregistered>>()", exception.Message, StringComparison.Ordinal);
		Assert.DoesNotContain("`", exception.Message, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(typeof(int))]
	[InlineData(typeof(Guid))]
	[InlineData(typeof(DateTimeOffset))]
	public void BuiltIns_NeedNoRegistration(Type valueType) => Assert.NotNull(Create(valueType));

	[Fact]
	public void Miss_RunsTheValueTypesModuleInitializer() =>
		Assert.Equal(typeof(OptionalJsonConverter<>).MakeGenericType(typeof(Probed)), Create(typeof(Probed)).GetType());

	[Fact]
	public void Probe_CoversEveryConstituentModule()
	{
		var modules = (IEnumerable<System.Reflection.Module>)typeof(OptionalJsonConverters)
			.GetMethod("ModulesOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
			.Invoke(null, [typeof(List<KeyValuePair<Probed, Registered[]>>)])!;

		Assert.Contains(typeof(Probed).Module, modules);
		Assert.Contains(typeof(List<>).Module, modules);
	}
}
