using System.Net;
using System.Results;
using System.Security.Authentication;

namespace System.Tests;

public sealed class HttpStatusCodeExtensionsTests
{
	[Fact]
	public void IsSuccess_2xx_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.OK.IsSuccess);
		Assert.True(HttpStatusCode.Created.IsSuccess);
		Assert.True(HttpStatusCode.NoContent.IsSuccess);
	}

	[Fact]
	public void IsSuccess_4xx_ReturnsFalse()
	{
		Assert.False(HttpStatusCode.BadRequest.IsSuccess);
		Assert.False(HttpStatusCode.NotFound.IsSuccess);
	}

	[Fact]
	public void IsSuccess_5xx_ReturnsFalse()
	{
		Assert.False(HttpStatusCode.InternalServerError.IsSuccess);
	}

	[Fact]
	public void IsFailure_4xx_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.BadRequest.IsFailure);
		Assert.True(HttpStatusCode.NotFound.IsFailure);
		Assert.True(HttpStatusCode.InternalServerError.IsFailure);
	}

	[Fact]
	public void IsFailure_2xx_ReturnsFalse()
	{
		Assert.False(HttpStatusCode.OK.IsFailure);
	}

	[Fact]
	public void IsFailure_1xx_ReturnsFalse()
	{
		Assert.False(((HttpStatusCode)100).IsFailure);
	}

	[Fact]
	public void IsInformational_1xx_ReturnsTrue()
	{
		Assert.True(((HttpStatusCode)100).IsInformational);
		Assert.True(((HttpStatusCode)101).IsInformational);
	}

	[Fact]
	public void IsInformational_2xx_ReturnsFalse()
	{
		Assert.False(HttpStatusCode.OK.IsInformational);
	}

	[Fact]
	public void IsOk_200_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.OK.IsOk);
	}

	[Fact]
	public void IsOk_Other_ReturnsFalse()
	{
		Assert.False(HttpStatusCode.Created.IsOk);
	}

	[Fact]
	public void IsCreated_201_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.Created.IsCreated);
	}

	[Fact]
	public void IsAccepted_202_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.Accepted.IsAccepted);
	}

	[Fact]
	public void IsNoContent_204_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.NoContent.IsNoContent);
	}

	[Fact]
	public void IsBadRequest_400_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.BadRequest.IsBadRequest);
	}

	[Fact]
	public void IsUnauthorized_401_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.Unauthorized.IsUnauthorized);
	}

	[Fact]
	public void IsForbidden_403_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.Forbidden.IsForbidden);
	}

	[Fact]
	public void IsNotFound_404_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.NotFound.IsNotFound);
	}

	[Fact]
	public void IsConflict_409_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.Conflict.IsConflict);
	}

	[Fact]
	public void IsInternalServerError_500_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.InternalServerError.IsInternalServerError);
	}

	[Fact]
	public void IsNotImplemented_501_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.NotImplemented.IsNotImplemented);
	}

	[Fact]
	public void IsBadGateway_502_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.BadGateway.IsBadGateway);
	}

	[Fact]
	public void IsServiceUnavailable_503_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.ServiceUnavailable.IsServiceUnavailable);
	}

	[Fact]
	public void IsGatewayTimeout_504_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.GatewayTimeout.IsGatewayTimeout);
	}

	[Fact]
	public void IsHttpVersionNotSupported_505_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.HttpVersionNotSupported.IsHttpVersionNotSupported);
	}

	[Fact]
	public void IsTooManyRequests_429_ReturnsTrue()
	{
		Assert.True(((HttpStatusCode)429).IsTooManyRequests);
	}

	[Fact]
	public void IsRedirect_3xx_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.MovedPermanently.IsRedirect);
		Assert.True(HttpStatusCode.Found.IsRedirect);
	}

	[Fact]
	public void IsRedirect_2xx_ReturnsFalse()
	{
		Assert.False(HttpStatusCode.OK.IsRedirect);
	}

	[Fact]
	public void IsClientError_4xx_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.BadRequest.IsClientError);
		Assert.True(HttpStatusCode.NotFound.IsClientError);
	}

	[Fact]
	public void IsServerError_5xx_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.InternalServerError.IsServerError);
		Assert.True(HttpStatusCode.BadGateway.IsServerError);
	}

	[Fact]
	public void IsValidationProblem_4xx_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.BadRequest.IsValidationProblem);
		Assert.True(HttpStatusCode.NotFound.IsValidationProblem);
	}

	[Fact]
	public void IsValidationProblem_5xx_ReturnsFalse()
	{
		Assert.False(HttpStatusCode.InternalServerError.IsValidationProblem);
	}

	[Fact]
	public void Detail_BadRequest_ReturnsGenericDetail()
	{
		var detail = HttpStatusCode.BadRequest.Detail;

		Assert.Equal("The request could not be processed.", detail);
	}

	[Fact]
	public void Detail_InternalServerError_ReturnsSpecificDetail()
	{
		var detail = HttpStatusCode.InternalServerError.Detail;

		Assert.Equal("An unexpected error occurred. Contact the administrator if it persists.", detail);
	}

	[Fact]
	public void Detail_EveryServerError_ReturnsTheServerDetail()
	{
		Assert.Equal("An unexpected error occurred. Contact the administrator if it persists.", HttpStatusCode.ServiceUnavailable.Detail);
		Assert.Equal("An unexpected error occurred. Contact the administrator if it persists.", HttpStatusCode.GatewayTimeout.Detail);
	}

	[Fact]
	public void Detail_Unauthorized_ReturnsSpecificDetail()
	{
		var detail = HttpStatusCode.Unauthorized.Detail;

		Assert.Equal("The request requires valid authentication credentials.", detail);
	}

	[Fact]
	public void Title_OK_ReturnsSuccess()
	{
		Assert.Equal("Success", HttpStatusCode.OK.Title);
	}

	[Fact]
	public void Title_NotFound_ReturnsNotFound()
	{
		Assert.Equal("Not Found", HttpStatusCode.NotFound.Title);
	}

	[Fact]
	public void Title_InternalServerError_ReturnsInternalServerError()
	{
		Assert.Equal("Internal Server Error", HttpStatusCode.InternalServerError.Title);
	}

	[Fact]
	public void Title_Unknown_ReturnsUnknown()
	{
		Assert.Equal("Unknown", ((HttpStatusCode)999).Title);
	}

	[Fact]
	public void EnsureSuccess_SuccessCode_DoesNotThrow()
	{
		HttpStatusCode.OK.EnsureSuccess();
	}

	[Fact]
	public void EnsureSuccess_FailureCode_ThrowsInvalidOperationException()
	{
		Assert.Throws<InvalidOperationException>(() => HttpStatusCode.NotFound.EnsureSuccess());
	}

	[Fact]
	public void Success_SuccessCode_ReturnsStatusCode()
	{
		HttpStatusCode result = HttpStatusCode.OK.Success();

		Assert.Equal(HttpStatusCode.OK, result);
	}

	[Fact]
	public void Success_FailureCode_ThrowsInvalidOperationException()
	{
		Assert.Throws<InvalidOperationException>(() => HttpStatusCode.BadRequest.Success());
	}

	[Fact]
	public void EnsureFailure_FailureCode_DoesNotThrow()
	{
		HttpStatusCode.BadRequest.EnsureFailure();
	}

	[Fact]
	public void EnsureFailure_SuccessCode_ThrowsInvalidOperationException()
	{
		Assert.Throws<InvalidOperationException>(() => HttpStatusCode.OK.EnsureFailure());
	}

	[Fact]
	public void Failure_SuccessCode_ThrowsInvalidOperationException()
	{
		Assert.Throws<InvalidOperationException>(() => HttpStatusCode.OK.Failure());
	}

	[Theory]
	[InlineData(HttpStatusCode.Continue)]
	[InlineData(HttpStatusCode.Found)]
	public void Failure_InformationalOrRedirectCode_ThrowsInvalidOperationException(HttpStatusCode code)
	{
		Assert.Throws<InvalidOperationException>(() => code.Failure());
	}

	[Fact]
	public void Failure_FailureCode_ReturnsStatusCode()
	{
		HttpStatusCode result = HttpStatusCode.BadRequest.Failure();

		Assert.Equal(HttpStatusCode.BadRequest, result);
	}

	[Theory]
	[InlineData(HttpStatusCode.Unauthorized, typeof(AuthenticationException))]
	[InlineData(HttpStatusCode.Forbidden, typeof(UnauthorizedAccessException))]
	[InlineData(HttpStatusCode.InternalServerError, typeof(InvalidOperationException))]
	[InlineData(HttpStatusCode.GatewayTimeout, typeof(TimeoutException))]
	public void GetException_MappedStatus_ReturnsSpecificException(HttpStatusCode code, Type expectedType)
	{
		Exception ex = code.GetException("message");

		Assert.IsType(expectedType, ex);
		Assert.Equal("message", ex.Message);
	}

	[Theory] // no BCL exception means these codes, a ResultException carries them
	[InlineData(HttpStatusCode.BadRequest)]
	[InlineData(HttpStatusCode.NotFound)]
	[InlineData(HttpStatusCode.MethodNotAllowed)]
	[InlineData(HttpStatusCode.RequestTimeout)]
	[InlineData(HttpStatusCode.Conflict)]
	[InlineData(HttpStatusCode.UnprocessableContent)]
	[InlineData(HttpStatusCode.TooManyRequests)]
	[InlineData(HttpStatusCode.NotImplemented)]
	[InlineData(HttpStatusCode.BadGateway)]
	[InlineData(HttpStatusCode.ServiceUnavailable)]
	public void GetException_OtherFailureStatus_ReturnsAResultExceptionCarryingTheCode(HttpStatusCode code)
	{
		var inner = new InvalidOperationException("inner");

		Exception ex = code.GetException("message", inner);

		ResultException resultException = Assert.IsType<ResultException>(ex);
		Assert.Equal(code, resultException.Result.StatusCode);
		Assert.Equal("message", resultException.Message);
		Assert.Same(inner, resultException.InnerException);
	}

	[Theory]
	[InlineData(HttpStatusCode.OK)]
	[InlineData(HttpStatusCode.Found)]
	public void GetException_NonFailureStatus_ReturnsHttpRequestExceptionCarryingTheCode(HttpStatusCode code)
	{
		Exception ex = code.GetException("message");

		HttpRequestException httpException = Assert.IsType<HttpRequestException>(ex);
		Assert.Equal(code, httpException.StatusCode);
	}

	public static TheoryData<HttpStatusCode> ErrorStatusCodes()
	{
		var data = new TheoryData<HttpStatusCode>();
		foreach (HttpStatusCode code in Enum.GetValues<HttpStatusCode>().Distinct())
		{
			if ((int)code is >= 400 and <= 599)
			{
				data.Add(code);
			}
		}

		return data;
	}

	[Theory]
	[MemberData(nameof(ErrorStatusCodes))]
	public void GetException_ThenGetHttpStatusCode_ReturnsTheSameCode(HttpStatusCode code)
	{
		HttpStatusCode roundTripped = code.GetException("message").GetHttpStatusCode();

		Assert.Equal(code, roundTripped);
	}

	[Fact]
	public void GetException_NullMessage_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => HttpStatusCode.BadRequest.GetException(null!));
	}

	[Fact]
	public void GetException_WithInnerException_IncludesInner()
	{
		var inner = new InvalidOperationException("inner");
		Exception ex = HttpStatusCode.BadRequest.GetException("msg", inner);

		Assert.Same(inner, ex.InnerException);
	}

	[Fact]
	public void IsPreconditionFailed_412_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.PreconditionFailed.IsPreconditionFailed);
	}

	[Fact]
	public void IsUnsupportedMediaType_415_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.UnsupportedMediaType.IsUnsupportedMediaType);
	}

	[Fact]
	public void IsRequestTimeout_408_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.RequestTimeout.IsRequestTimeout);
	}

	[Fact]
	public void IsMethodNotAllowed_405_ReturnsTrue()
	{
		Assert.True(HttpStatusCode.MethodNotAllowed.IsMethodNotAllowed);
	}
}
