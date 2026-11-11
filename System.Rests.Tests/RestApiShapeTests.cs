using Microsoft.Extensions.Logging;

namespace System.Rests.Tests;

/// <summary>The shape of the public API (tests may reflect; the library may not).</summary>
public sealed class RestApiShapeTests
{
	[Fact]
	public void DataFormat_IsGone()
	{
		Assert.Null(typeof(RestAttribute).GetProperty("DataFormat"));
		Assert.Null(typeof(RestSettings).GetNestedType("DataFormat"));
		Assert.Null(typeof(RestSettings.ContentType).GetField("DataFormats"));
	}

	[Theory]
	[InlineData("Json")]
	[InlineData("JsonPatch")]
	[InlineData("OctetStream")]
	[InlineData("TextPlain")]
	public void ContentTypeDuplicatesOfMediaTypeNames_AreGone(string name) =>
		Assert.Null(typeof(RestSettings.ContentType).GetField(name));

	[Fact]
	public void LogLevel_IsTheLoggingLogLevel() =>
		Assert.Equal(typeof(LogLevel), typeof(RestLoggingOptions).GetProperty(nameof(RestLoggingOptions.LogLevel))!.PropertyType);

	[Fact]
	public void BuilderTakesAPath() =>
		Assert.All(
			typeof(RestRequestBuilder).GetMethods().Where(method => method.Name is "Get" or "Post" or "Patch"),
			method => Assert.Contains(method.GetParameters()[1].Name, new[] { "path", "pathFactory" }));

	[Fact]
	public void StreamDeserializers_HaveNoResultType()
	{
		Assert.Null(typeof(IRestStreamDeserializer).GetProperty("ResultType"));
		Assert.Null(typeof(IRestStreamPagedDeserializer).GetProperty("ResultType"));
	}

	[Fact]
	public void UriHelpers_LiveInRestUriExtensions()
	{
		Assert.NotNull(typeof(RestClient).Assembly.GetType("System.Rests.RestUriExtensions"));
		Assert.Null(typeof(RestClient).Assembly.GetType("System.Rests.RequestBuilders.HttpClientRequestQueryStringExtensions"));
		Assert.Null(typeof(RequestBuilders.RestPathStringComposer).GetMethod("AddPathString"));
	}
}
