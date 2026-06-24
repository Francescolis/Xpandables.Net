namespace AspNetCore.Net.Tests;

using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

public sealed class HttpContextExtensionsTests
{
	[Fact]
	public void GetJsonSerializerOptions_ThrowsArgumentNullException_WhenContextIsNull()
	{
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
			((HttpContext)null!).GetJsonSerializerOptions());
		Assert.Equal("context", exception.ParamName);
	}

	[Fact]
	public void GetJsonSerializerOptions_ReturnsOptions_FromServices()
	{
		var services = new ServiceCollection();
		services.ConfigureHttpJsonOptions(options =>
			options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower);
		ServiceProvider provider = services.BuildServiceProvider();
		var context = new DefaultHttpContext { RequestServices = provider };

		JsonSerializerOptions options = context.GetJsonSerializerOptions();

		Assert.Same(JsonNamingPolicy.SnakeCaseLower, options.PropertyNamingPolicy);
	}

	[Fact]
	public void GetMvcJsonSerializerOptions_ThrowsArgumentNullException_WhenContextIsNull()
	{
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
			((HttpContext)null!).GetMvcJsonSerializerOptions());
		Assert.Equal("context", exception.ParamName);
	}

	[Fact]
	public void GetMvcJsonSerializerOptions_ReturnsOptions_FromServices()
	{
		var services = new ServiceCollection();
		services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(options =>
			options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);
		ServiceProvider provider = services.BuildServiceProvider();
		var context = new DefaultHttpContext { RequestServices = provider };

		JsonSerializerOptions options = context.GetMvcJsonSerializerOptions();

		Assert.Same(JsonNamingPolicy.CamelCase, options.PropertyNamingPolicy);
	}

	[Fact]
	public void GetJsonSerializerOptionsOrDefault_ThrowsArgumentNullException_WhenContextIsNull()
	{
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
			((HttpContext)null!).GetJsonSerializerOptionsOrDefault());
		Assert.Equal("context", exception.ParamName);
	}

	[Fact]
	public void GetJsonSerializerOptionsOrDefault_ReturnsDefault_WhenNoOptionsRegistered()
	{
		ServiceProvider services = new ServiceCollection().BuildServiceProvider();
		var context = new DefaultHttpContext { RequestServices = services };

		JsonSerializerOptions options = context.GetJsonSerializerOptionsOrDefault();

		Assert.NotNull(options);
	}

	[Fact]
	public void GetMvcJsonSerializerOptionsOrDefault_ThrowsArgumentNullException_WhenContextIsNull()
	{
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
			((HttpContext)null!).GetMvcJsonSerializerOptionsOrDefault());
		Assert.Equal("context", exception.ParamName);
	}

	[Fact]
	public void GetMvcJsonSerializerOptionsOrDefault_ReturnsDefault_WhenNoOptionsRegistered()
	{
		ServiceProvider services = new ServiceCollection().BuildServiceProvider();
		var context = new DefaultHttpContext { RequestServices = services };

		JsonSerializerOptions options = context.GetMvcJsonSerializerOptionsOrDefault();

		Assert.NotNull(options);
	}

	[Fact]
	public void GetContentType_ThrowsArgumentNullException_WhenContextIsNull()
	{
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
			((HttpContext)null!).GetContentType());
		Assert.Equal("context", exception.ParamName);
	}

	[Fact]
	public void GetContentType_ReturnsNull_WhenNoEndpointMetadata()
	{
		var context = new DefaultHttpContext();

		var contentType = context.GetContentType();

		Assert.Null(contentType);
	}

	[Fact]
	public void GetContentType_ReturnsDefault_WhenOverloadCalled()
	{
		var context = new DefaultHttpContext();

		var contentType = context.GetContentType("application/json");

		Assert.Equal("application/json", contentType);
	}

	[Fact]
	public void GetContentType_WithDefault_ThrowsArgumentNullException_WhenContextIsNull()
	{
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
			((HttpContext)null!).GetContentType("text/plain"));
		Assert.Equal("context", exception.ParamName);
	}

	[Fact]
	public void GetEncoding_ThrowsArgumentNullException_WhenContextIsNull()
	{
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
			((HttpContext)null!).GetEncoding());
		Assert.Equal("context", exception.ParamName);
	}

	[Fact]
	public void GetEncoding_ReturnsUtf8_WhenNoContentType()
	{
		var context = new DefaultHttpContext();
		context.Response.ContentType = "text/plain; charset=utf-8";

		Encoding encoding = context.GetEncoding();

		Assert.Equal(Encoding.UTF8, encoding);
	}
}
