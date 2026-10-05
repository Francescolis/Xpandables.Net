using System.Optionals;
using System.Results;
using System.Text.Json;

namespace System.Net.Tests;

/// <summary>JSON metadata comes from a source-generated resolver, whether or not the app is AOT (System.Net re-review).</summary>
public sealed class DefaultJsonSerializerContextTests
{
	[Fact]
	public void NoResolver_Throws()
	{
		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
			new DefaultJsonSerializerContext(new JsonSerializerOptions { Converters = { new OptionalJsonConverterFactory() } }));

		Assert.Contains("TypeInfoResolverChain", exception.Message, StringComparison.Ordinal);
		Assert.Contains("ElementEntryContext.Default", exception.Message, StringComparison.Ordinal);
		Assert.DoesNotContain("StateContext", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void WithChain_Resolves()
	{
		var options = new JsonSerializerOptions { TypeInfoResolverChain = { System.Collections.ElementCollectionContext.Default, OptionalJsonContext.Default } };

		var context = new DefaultJsonSerializerContext(options);

		Assert.Equal(typeof(Optional<int>), context.ResolveJsonTypeInfo(typeof(Optional<int>)).Type);
	}

	[Fact]
	public void GetReadOnlyTypeInfo_WithoutResolver_Throws() =>
		Assert.Throws<InvalidOperationException>(() => new JsonSerializerOptions().GetReadOnlyTypeInfo(typeof(int)));
}
