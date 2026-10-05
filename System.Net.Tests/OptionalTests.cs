using System.Collections;
using System.Optionals;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace System.Net.Tests;

public sealed class OptionalTests
{
	[Fact]
	public void Default_IsEmpty() => AssertEmpty(default(Optional<string>), "x");

	[Fact]
	public void Empty_IsEmpty() => AssertEmpty(Optional.Empty<string>(), "x");

	[Fact]
	public void Some_WithNull_IsEmpty() => AssertEmpty(Optional.Some<string?>(null), "x");

	[Fact]
	public void Map_ReturningNull_IsEmpty()
	{
		Optional<string?> mapped = Optional.Some<string?>("a").Map(static _ => (string?)null);

		AssertEmpty(mapped, "x");
	}

	[Fact]
	public void Bind_ReturningNull_IsEmpty()
	{
		Optional<string?> bound = Optional.Some("a").Bind(static _ => (string?)null);

		AssertEmpty(bound, "x");
	}

	[Fact]
	public void Some_WithValueTypeDefault_IsNotEmpty()
	{
		Optional<int> zero = Optional.Some(0);

		Assert.True(zero.IsNotEmpty);
		Assert.Equal(0, zero.Value);
		Assert.Equal(0, zero.GetValueOrDefault(5));
		Assert.Equal(0, zero.GetValueOrDefault(() => 5));
	}

	[Fact]
	public void Some_WithValue_ReturnsValue()
	{
		Optional<string> some = Optional.Some("a");

		Assert.True(some.IsNotEmpty);
		Assert.Equal("a", some.Value);
		Assert.Equal("a", some.GetValueOrDefault("x"));
		Assert.Equal("a", some.GetValueOrDefault(() => "x"));
	}

	private static void AssertEmpty<T>(Optional<T> optional, T fallback)
	{
		Assert.True(optional.IsEmpty);
		Assert.False(optional.IsNotEmpty);
		Assert.Throws<InvalidOperationException>(() => optional.Value);
		Assert.Equal(fallback, optional.GetValueOrDefault(fallback));
		Assert.Equal(fallback, optional.GetValueOrDefault(() => fallback));
		Assert.Empty(optional);
	}

	[Fact]
	public void GetEnumerator_Some_YieldsTheValueOnce()
	{
		Assert.Equal(new[] { 42 }, Optional.Some(42).ToArray());
	}

	[Fact]
	public void GetEnumerator_SomeNull_YieldsNothing()
	{
		Assert.Empty(Optional.Some<string?>(null));
	}

	[Fact]
	public void GetEnumerator_Empty_YieldsNothing()
	{
		Assert.Empty(Optional.Empty<int>());
	}

	[Fact]
	public void StructuralCompareTo_UsesTheSuppliedComparer()
	{
		IStructuralComparable one = Optional.Some(1);
		IComparer descending = Comparer<int>.Create(static (x, y) => y.CompareTo(x));

		Assert.True(one.CompareTo(Optional.Some(2), descending) > 0);
		Assert.True(one.CompareTo(2, descending) > 0);
		Assert.Equal(-1, ((IStructuralComparable)Optional.Empty<int>()).CompareTo(Optional.Some(2), descending));
		Assert.Equal(1, one.CompareTo(Optional.Empty<int>(), descending));
		Assert.Equal(0, ((IStructuralComparable)Optional.Empty<int>()).CompareTo(Optional.Empty<int>(), descending));
	}

	[Fact] // deferred minor N17: an empty optional sorts before a value; another type sorts after
	public void StructuralCompareTo_EmptyAgainstAValue_SortsFirst_AnotherType_SortsLast()
	{
		IStructuralComparable empty = Optional.Empty<int>();
		IStructuralComparable one = Optional.Some(1);
		IComparer comparer = Comparer<int>.Default;

		Assert.Equal(-1, empty.CompareTo(2, comparer));
		Assert.Equal(-1, one.CompareTo("not an int", comparer));
	}

	[Fact] // final review M2: null is an empty optional, as for CompareTo(T?), and null sorts first (.NET convention)
	public void StructuralCompareTo_Null_ActsAsEmpty()
	{
		IStructuralComparable empty = Optional.Empty<string>();
		IStructuralComparable some = Optional.Some("a");
		IComparer comparer = StringComparer.Ordinal;

		Assert.Equal(1, some.CompareTo(null, comparer));
		Assert.Equal(0, empty.CompareTo(null, comparer));
		Assert.Equal(Optional.Some("a").CompareTo((string?)null), some.CompareTo(null, comparer));
	}

	[Fact] // final review M2: two empty optionals are structurally equal, as their CompareTo and record equality say
	public void StructuralEquals_TwoEmpties_AreEqual()
	{
		IStructuralEquatable empty = Optional.Empty<string>();

		Assert.True(empty.Equals(Optional.Empty<string>(), StringComparer.Ordinal));
		Assert.False(empty.Equals(Optional.Some("a"), StringComparer.Ordinal));
		Assert.Equal(empty.GetHashCode(StringComparer.Ordinal), ((IStructuralEquatable)Optional.Empty<string>()).GetHashCode(StringComparer.Ordinal));
	}

	[Fact] // deferred minor N17: the unwrap to T is explicit only
	public void Unwrap_IsExplicitOnly()
	{
		MethodInfo[] conversions = [.. typeof(Optional<int>).GetMethods(BindingFlags.Public | BindingFlags.Static)
			.Where(method => method.ReturnType == typeof(int) && method.GetParameters() is [{ ParameterType: var parameter }] && parameter == typeof(Optional<int>))];

		Assert.Equal(["op_Explicit"], conversions.Select(method => method.Name));
	}

	[Fact] // enumerating an optional allocates no iterator (OptionalPassTests measures it)
	public void GetEnumerator_YieldsTheValueOnce_AndNothingWhenEmpty()
	{
		Assert.Empty(Optional.Empty<int>());
		Assert.Equal([3], Optional.Some(3));

		Optional<int>.Enumerator enumerator = Optional.Some(3).GetEnumerator();
		Assert.True(enumerator.MoveNext());
		Assert.Equal(3, enumerator.Current);
		Assert.False(enumerator.MoveNext());
		enumerator.Reset();
		Assert.True(enumerator.MoveNext());
	}

	[Fact]
	public void StructuralCompareTo_NullComparer_Throws()
	{
		IStructuralComparable one = Optional.Some(1);

		Assert.Throws<ArgumentNullException>(() => one.CompareTo(Optional.Some(2), null!));
	}

	[Fact]
	public void ExplicitConversion_Some_ReturnsTheValue()
	{
		Optional<int> optional = Optional.Some(5);

		Assert.Equal(5, (int)optional);
	}

	[Fact]
	public void Comparison_WithRawValue_StillCompilesThroughOptionalConversion()
	{
		Optional<int> optional = Optional.Some(5);

		Assert.True(optional < 6);
		Assert.True(optional >= 5);
		Assert.False(Optional.Empty<int>() > 0);
	}

	[Fact]
	public void Json_RoundTripsTwiceWithTheSameOptions()
	{
		JsonSerializerOptions options = new()
		{
			Converters = { new OptionalJsonConverterFactory() },
			TypeInfoResolver = OptionalJsonContext.Default
		};

		for (int i = 0; i < 2; i++)
		{
			Assert.Equal("42", JsonSerializer.Serialize(Optional.Some(42), options));
			Assert.Equal(42, JsonSerializer.Deserialize<Optional<int>>("42", options).Value);
			Assert.True(JsonSerializer.Deserialize<Optional<int>>("null", options).IsEmpty);
		}
	}

	[Fact]
	public void Json_SharedConverterInstance_UsesTheOptionsOfEachCall()
	{
		OptionalJsonConverter<int> converter = new();
		JsonSerializerOptions plain = new()
		{
			Converters = { converter },
			TypeInfoResolver = new DefaultJsonTypeInfoResolver()
		};
		JsonSerializerOptions quoted = new()
		{
			Converters = { converter },
			TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
			NumberHandling = JsonNumberHandling.WriteAsString
		};

		Assert.Equal("5", JsonSerializer.Serialize(Optional.Some(5), plain));
		Assert.Equal("\"5\"", JsonSerializer.Serialize(Optional.Some(5), quoted));
	}

	[Fact]
	public void Json_RoundTripsThroughTheSourceGeneratedContextAlone()
	{
		Assert.Equal("7", JsonSerializer.Serialize(Optional.Some(7), OptionalJsonContext.Default.OptionalInt32));

		Optional<int> some = JsonSerializer.Deserialize("7", OptionalJsonContext.Default.OptionalInt32);
		Assert.True(some.IsNotEmpty);
		Assert.Equal(7, some.Value);

		Assert.Equal("null", JsonSerializer.Serialize(Optional.Empty<int>(), OptionalJsonContext.Default.OptionalInt32));

		Optional<int> empty = JsonSerializer.Deserialize("null", OptionalJsonContext.Default.OptionalInt32);
		Assert.True(empty.IsEmpty);
	}

	[Fact]
	public void Json_RoundTripsThroughAUserContextDeclaringTheFactory()
	{
		Assert.Equal("""{"Name":"x"}""", JsonSerializer.Serialize(new OptionalDto(Optional.Some("x")), OptionalUserContext.Default.OptionalDto));
		Assert.Equal("""{"Name":null}""", JsonSerializer.Serialize(new OptionalDto(Optional.Empty<string>()), OptionalUserContext.Default.OptionalDto));

		OptionalDto some = JsonSerializer.Deserialize("""{"Name":"x"}""", OptionalUserContext.Default.OptionalDto)!;
		Assert.Equal("x", some.Name.Value);

		OptionalDto empty = JsonSerializer.Deserialize("""{"Name":null}""", OptionalUserContext.Default.OptionalDto)!;
		Assert.True(empty.Name.IsEmpty);
	}
}

public sealed record OptionalDto(Optional<string> Name);

[JsonSourceGenerationOptions(Converters = [typeof(OptionalJsonConverterFactory)])]
[JsonSerializable(typeof(OptionalDto))]
internal sealed partial class OptionalUserContext : JsonSerializerContext;
