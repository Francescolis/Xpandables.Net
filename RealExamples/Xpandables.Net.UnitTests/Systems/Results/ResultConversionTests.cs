using System.Net;
using System.Results;

using FluentAssertions;

namespace Xpandables.Net.UnitTests.Systems.Results;

public sealed class ResultConversionTests
{
	[Fact]
	public void NaturalUpcast_FromGenericToBase_PreservesRuntimeType()
	{
		// Arrange
		Result<int> typedResult = Result.Success(42);

		// Act — natural reference upcast via inheritance
		Result result = typedResult;

		// Assert
		Result<int> success = Assert.IsType<Result<int>>(result);
		Assert.Equal(HttpStatusCode.OK, success.StatusCode);
		success.Value.Should().Be(42);
		Assert.Same(typedResult, result);
	}

	[Fact]
	public void Cast_FromNonGenericSuccessToGeneric_PreservesCompatibleValue()
	{
		// Arrange
		Result source = Result.Success("payload");

		// Act
		Result<string> typed = source.ToResult<string>();

		// Assert
		Assert.Equal(HttpStatusCode.OK, typed.StatusCode);
		Assert.Equal("payload", typed.Value);
	}

	[Fact]
	public void Cast_FromNonGenericSuccessToGeneric_IncompatibleValueUsesDefault()
	{
		// Arrange
		Result source = Result.Success(123);

		// Act
		Result<string> typed = source.ToResult<string>();

		// Assert
		Assert.Equal(HttpStatusCode.OK, typed.StatusCode);
		Assert.Null(typed.Value);
	}

	[Fact]
	public void Cast_FromGenericToNonGeneric_PreservesMetadataAndValue()
	{
		// Arrange
		Result<int> original = Result.Success(42);

		// Act
		Result converted = original;

		// Assert
		Assert.Equal(HttpStatusCode.OK, converted.StatusCode);
		converted.GetObjectValue().Should().Be(42);
	}
}
