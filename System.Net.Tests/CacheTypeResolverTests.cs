using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

namespace System.Net.Tests;

public sealed class CacheTypeResolverTests
{
	private static CacheTypeResolver CreateResolver() =>
		new(new Dictionary<string, Type>
		{
			["Order"] = typeof(OrderPlaced),
			["Ordering.OrderShipped.v1"] = typeof(OrderShipped),
		});

	[Fact]
	public void Resolve_returns_the_type_registered_under_the_name()
	{
		CacheTypeResolver resolver = CreateResolver();

		Assert.Equal(typeof(OrderPlaced), resolver.Resolve("Order"));
		Assert.Equal(typeof(OrderShipped), resolver.Resolve("Ordering.OrderShipped.v1"));
	}

	[Fact]
	public void TryResolve_returns_null_for_an_unknown_name()
	{
		Assert.Null(CreateResolver().TryResolve("Unknown"));
	}

	[Fact]
	public void Resolve_throws_InvalidOperationException_naming_the_unknown_type()
	{
		InvalidOperationException exception =
			Assert.Throws<InvalidOperationException>(() => CreateResolver().Resolve("Unknown"));

		Assert.Contains("'Unknown'", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void Lookup_is_ordinal_and_case_sensitive()
	{
		Assert.Null(CreateResolver().TryResolve("order"));
	}

	[Fact]
	public void Lookup_stays_ordinal_when_the_source_map_ignores_case()
	{
		var source = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase) { ["Order"] = typeof(OrderPlaced) };

		var resolver = new CacheTypeResolver(source);

		Assert.Equal(typeof(OrderPlaced), resolver.Resolve("Order"));
		Assert.Null(resolver.TryResolve("ORDER"));
	}

	[Fact]
	public void Later_changes_to_the_source_map_are_not_observed()
	{
		var source = new Dictionary<string, Type> { ["Order"] = typeof(OrderPlaced) };
		var resolver = new CacheTypeResolver(source);

		source["Order"] = typeof(OrderShipped);
		source["Late"] = typeof(OrderShipped);

		Assert.Equal(typeof(OrderPlaced), resolver.Resolve("Order"));
		Assert.Null(resolver.TryResolve("Late"));
	}

	[Fact]
	public void Instances_do_not_share_state()
	{
		var first = new CacheTypeResolver(new Dictionary<string, Type> { ["Order"] = typeof(OrderPlaced) });
		var second = new CacheTypeResolver(new Dictionary<string, Type>());

		Assert.Equal(typeof(OrderPlaced), first.TryResolve("Order"));
		Assert.Null(second.TryResolve("Order"));
	}

	[Fact]
	public void Null_arguments_throw_ArgumentNullException()
	{
		CacheTypeResolver resolver = CreateResolver();

		Assert.Throws<ArgumentNullException>(() => new CacheTypeResolver(null!));
		Assert.Throws<ArgumentNullException>(() => resolver.TryResolve(null!));
		Assert.Throws<ArgumentNullException>(() => resolver.Resolve(null!));
	}

	[Fact]
	public void CacheTypeAttribute_name_defaults_to_null()
	{
		Assert.Null(new CacheTypeAttribute().Name);
	}

	[Fact]
	public void CacheTypeAttribute_keeps_the_given_name()
	{
		Assert.Equal("Ordering.OrderPlaced.v1", new CacheTypeAttribute("Ordering.OrderPlaced.v1").Name);
	}

	[Theory]
	[InlineData("")]
	[InlineData("   ")]
	public void CacheTypeAttribute_rejects_an_empty_or_whitespace_name(string name)
	{
		ArgumentException exception = Assert.Throws<ArgumentException>(() => new CacheTypeAttribute(name));

		Assert.Equal("name", exception.ParamName);
	}

	[Fact]
	public void CacheTypeAttribute_targets_classes_and_structs_once_and_is_not_inherited()
	{
		AttributeUsageAttribute usage = typeof(CacheTypeAttribute).GetCustomAttribute<AttributeUsageAttribute>()!;

		Assert.Equal(AttributeTargets.Class | AttributeTargets.Struct, usage.ValidOn);
		Assert.False(usage.Inherited);
		Assert.False(usage.AllowMultiple);
	}

	[Fact]
	public void AddXCacheTypeResolver_generic_registers_a_custom_resolver_as_a_singleton()
	{
		ServiceCollection services = new();
		services.AddXCacheTypeResolver<FixedCacheTypeResolver>();

		using ServiceProvider provider = services.BuildServiceProvider();
		ICacheTypeResolver first = provider.GetRequiredService<ICacheTypeResolver>();

		Assert.IsType<FixedCacheTypeResolver>(first);
		Assert.Same(first, provider.GetRequiredService<ICacheTypeResolver>());
	}

	[Fact]
	public void AddXCacheTypeResolver_type_registers_a_custom_resolver_as_a_singleton()
	{
		ServiceCollection services = new();
		services.AddXCacheTypeResolver(typeof(FixedCacheTypeResolver));

		using ServiceProvider provider = services.BuildServiceProvider();

		Assert.IsType<FixedCacheTypeResolver>(provider.GetRequiredService<ICacheTypeResolver>());
	}

	[Fact] // each project calls its own AddX{Assembly}CacheTypes(): the contributions add up
	public void AddXCacheTypes_merges_the_contributions_of_every_assembly()
	{
		var services = new ServiceCollection();
		services.AddXCacheTypes(new CacheTypeRegistration("Ordering", new Dictionary<string, Type> { ["Order"] = typeof(OrderPlaced) }));
		services.AddXCacheTypes(new CacheTypeRegistration("Shipping", new Dictionary<string, Type> { ["Shipped"] = typeof(OrderShipped) }));
		services.AddXCacheTypes(new CacheTypeRegistration("Ordering", new Dictionary<string, Type> { ["Ignored"] = typeof(string) }));
		using ServiceProvider provider = services.BuildServiceProvider();

		ICacheTypeResolver resolver = provider.GetRequiredService<ICacheTypeResolver>();

		Assert.Equal(typeof(OrderPlaced), resolver.Resolve("Order"));
		Assert.Equal(typeof(OrderShipped), resolver.Resolve("Shipped"));
		Assert.Null(resolver.TryResolve("Ignored"));
		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(ICacheTypeResolver));
	}

	[Fact]
	public void AddXCacheTypes_refuses_one_name_for_two_types()
	{
		var services = new ServiceCollection();
		services.AddXCacheTypes(new CacheTypeRegistration("Ordering", new Dictionary<string, Type> { ["Order"] = typeof(OrderPlaced) }));
		services.AddXCacheTypes(new CacheTypeRegistration("Shipping", new Dictionary<string, Type> { ["Order"] = typeof(OrderShipped) }));
		using ServiceProvider provider = services.BuildServiceProvider();

		InvalidOperationException exception =
			Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<ICacheTypeResolver>());

		Assert.Contains("'Order'", exception.Message, StringComparison.Ordinal);
	}

	private sealed class OrderPlaced;

	private sealed class OrderShipped;
}

internal sealed class FixedCacheTypeResolver : ICacheTypeResolver
{
	public Type Resolve(string typeName) => typeof(string);

	public Type? TryResolve(string typeName) => typeof(string);
}
