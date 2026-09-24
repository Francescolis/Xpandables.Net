namespace System.Net.Tests;

/// <summary>
/// The process-wide type registry.
/// <list type="bullet">
/// <item>A whole-assembly scan threw at startup: compiler-generated closure classes are all named
/// <c>&lt;&gt;c</c>, and two different types under one name was an error.</item>
/// <item>Scans registered types under their CLR name, so a type with a declared stable name could not be
/// resolved under the name it is written with.</item>
/// <item>Two unrelated types sharing a simple name made the whole scan fail, instead of only that name.</item>
/// </list>
/// </summary>
public sealed class CacheTypeResolverTests
{
	private static readonly Predicate<Type> NotTheClash = static type => type.DeclaringType != typeof(ExplicitClash);

	[Fact]
	public void A_Whole_Assembly_Scan_Should_Not_Trip_Over_Compiler_Generated_Types()
	{
		Exception? failure = Record.Exception(() =>
			CacheTypeResolver.RegisterAssemblies(NotTheClash, typeof(CacheTypeResolverTests).Assembly));

		Assert.Null(failure);
		Assert.Null(new CacheTypeResolver().TryResolve("<>c"));
	}

	[Fact]
	public void A_Scanned_Type_Should_Resolve_Under_Its_Declared_Name()
	{
		CacheTypeResolver.RegisterAssemblies(NotTheClash, typeof(CacheTypeResolverTests).Assembly);

		var resolver = new CacheTypeResolver();

		Assert.Equal(typeof(Renamed), resolver.Resolve("Registry.Tests.Renamed.v1"));
		Assert.Equal("Registry.Tests.Renamed.v1", CacheTypeResolver.GetRegisteredName(typeof(Renamed)));
	}

	[Fact]
	public void Two_Types_Sharing_A_Simple_Name_Should_Make_Only_That_Name_Ambiguous()
	{
		CacheTypeResolver.RegisterAssemblies(NotTheClash, typeof(CacheTypeResolverTests).Assembly);

		var resolver = new CacheTypeResolver();

		Assert.Null(resolver.TryResolve(nameof(First.Twin)));
		InvalidOperationException ambiguous = Assert.Throws<InvalidOperationException>(() => resolver.Resolve(nameof(First.Twin)));
		Assert.Contains(typeof(First.Twin).FullName!, ambiguous.Message, StringComparison.Ordinal);
		Assert.Contains(typeof(Second.Twin).FullName!, ambiguous.Message, StringComparison.Ordinal);
		Assert.Equal(typeof(CacheTypeResolverTests), resolver.Resolve(nameof(CacheTypeResolverTests)));
	}

	[Fact]
	public void Two_Types_Declaring_The_Same_Name_Should_Throw()
	{
		InvalidOperationException clash = Assert.Throws<InvalidOperationException>(() =>
			CacheTypeResolver.RegisterAssemblies(
				static type => type.DeclaringType == typeof(ExplicitClash),
				typeof(CacheTypeResolverTests).Assembly));

		Assert.Contains("Registry.Tests.Clash", clash.Message, StringComparison.Ordinal);
	}

	[RegisteredTypeName("Registry.Tests.Renamed.v1")]
	private sealed class Renamed;

	private static class First
	{
		public sealed class Twin;
	}

	private static class Second
	{
		public sealed class Twin;
	}

	private static class ExplicitClash
	{
		[RegisteredTypeName("Registry.Tests.Clash")]
		public sealed class One;

		[RegisteredTypeName("Registry.Tests.Clash")]
		public sealed class Other;
	}
}
