using System.Collections;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>R2: a definition without factories is computed once; what it hands out cannot change it.</summary>
public sealed class RestDefinitionTests
{
	[Fact]
	public void StaticDefinition_BuildsItsAttributeOnce()
	{
		IRestRequest request = RestRequestBuilder.Create().Get("/static").WithHeaders(ElementCollection.With("X-A", "1")).Build();
		using ServiceProvider services = new ServiceCollection().BuildServiceProvider();

		RestAttribute first = ((IRestAttributeBuilder)request).Build(services);
		RestAttribute second = ((IRestAttributeBuilder)request).Build(services);

		Assert.Same(first, second);
	}

	[Fact]
	public void Headers_HandedOut_AreReadOnly()
	{
		IRestRequest request = RestRequestBuilder.Create().Get("/static").WithHeaders(ElementCollection.With("X-A", "1")).Build();

		IReadOnlyCollection<ElementEntry> headers = ((IRestHeader)request).GetHeaders();

		Assert.False(headers is ICollection<ElementEntry> { IsReadOnly: false });
		Assert.IsNotType<ElementCollection>(headers);
	}
}
