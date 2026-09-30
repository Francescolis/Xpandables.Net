using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>
/// Requests completed by the RestRequestGenerator (System.Rests R1, spec amendment A): the runtime reads their attribute
/// through the generated <see cref="IRestAttributeBuilder"/>; no registry, no lookup layer.
/// </summary>
public sealed partial class RestGeneratedRequestTests
{
	private static readonly RestAttributeProvider Provider = new();
	private static readonly IServiceProvider Services = new ServiceCollection().BuildServiceProvider();

	[Fact]
	public void AttributedRequest_BuildsItsAttributeEachTime()
	{
		RestAttribute first = Provider.GetRestAttribute(new ItemRequest(), Services);
		RestAttribute second = Provider.GetRestAttribute(new ItemRequest(), Services);

		Assert.IsType<RestGetAttribute>(first);
		Assert.Equal("/items/{id}", first.Path);
		Assert.True(first.IsSecured);
		Assert.NotSame(first, second);
	}

	[Fact] // Review Focus 2
	public void GenericRequest_BuildsTheAttributeOfItsDeclaration() =>
		Assert.Equal("/page", Provider.GetRestAttribute(new PageRequest<int>(), Services).Path);

	[Fact]
	public void RequestWithoutAttributeOrBuilder_MessageNamesPartialAndXrr005()
	{
		RestConfigurationException error = Assert.Throws<RestConfigurationException>(() => Provider.GetRestAttribute(new UndecoratedRequest(), Services));

		Assert.Contains("UndecoratedRequest", error.Message, StringComparison.Ordinal);
		Assert.Contains("partial", error.Message, StringComparison.Ordinal);
		Assert.Contains("XRR005", error.Message, StringComparison.Ordinal);
	}

	[Theory] // spec amendment A and C: the registry and the deserializer lookup layer are gone
	[InlineData("RestRequests")]
	[InlineData("RestRequestMetadata")]
	[InlineData("IRestStreamDeserializerFactory")]
	[InlineData("IRestStreamPagedDeserializerFactory")]
	[InlineData("IRestStreamDeserializerProvider")]
	[InlineData("IRestStreamPagedDeserializerProvider")]
	[InlineData("RestStreamDeserializerFactory")]
	[InlineData("RestStreamPagedDeserializerFactory")]
	[InlineData("RestStreamDeserializerProvider")]
	[InlineData("RestStreamPagedDeserializerProvider")]
	public void RemovedType_IsGone(string name) =>
		Assert.Null(typeof(IRestRequest).Assembly.GetType("System.Rests." + name));

	[RestGet("/items/{id}", IsSecured = true)]
	private sealed partial class ItemRequest : IRestRequest;

	[RestGet("/page")]
	private sealed partial class PageRequest<T> : IRestRequest;
}
