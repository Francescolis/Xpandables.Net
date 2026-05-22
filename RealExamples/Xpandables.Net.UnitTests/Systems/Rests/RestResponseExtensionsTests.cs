/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using FluentAssertions;
using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Rests;
using System.Rests.Abstractions;
using System.Results;

namespace Xpandables.Net.UnitTests.Systems.Rests;

public sealed class RestResponseExtensionsTests
{
	[Fact]
	public void WhenConvertingSuccessfulRestResponseThenShouldReturnSuccessResult()
	{
		// Arrange
		var headers = ElementCollection.With("x-correlation-id", "abc-123");
		RestResponse response = new()
		{
			StatusCode = HttpStatusCode.Created,
			Headers = headers,
			Version = HttpVersion.Version20
		};

		// Act
		var result = response.ToResult();

		// Assert
		result.Should().BeOfType<SuccessResult>();
		var success = (SuccessResult)result;
		success.StatusCode.Should().Be(HttpStatusCode.Created);
		success.Title.Should().Be(HttpStatusCode.Created.Title);
		success.Detail.Should().Be(HttpStatusCode.Created.Detail);
		success.Headers["x-correlation-id"]!.Value.Values.Should().ContainSingle().Which.Should().Be("abc-123");
	}

	[Fact]
	public void WhenConvertingFailureRestResponseWithProblemDetailsExceptionThenShouldCaptureExceptionAndErrors()
	{
		// Arrange
		Exception exception = new InvalidOperationException("""
			Response status code does not indicate success: 409 (Conflict). {
			  "status": 409,
			  "title": "Conflict",
			  "detail": "Please refer to the errors property for additional details",
			  "errors": {
				"Phone": [ "already exists" ]
			  }
			}
			""");

		RestResponse response = new()
		{
			StatusCode = HttpStatusCode.Conflict,
			Headers = ElementCollection.With("x-request-id", "req-1"),
			Version = HttpVersion.Version11,
			Exception = exception
		};

		// Act
		var result = response.ToResult();

		// Assert
		result.Should().BeOfType<FailureResult>();
		var failure = (FailureResult)result;
		failure.StatusCode.Should().Be(HttpStatusCode.Conflict);
		failure.Title.Should().Be(HttpStatusCode.Conflict.Title);
		failure.Detail.Should().Be(HttpStatusCode.Conflict.Detail);
		failure.Exception.Should().BeSameAs(exception);
		failure.Errors["Phone"]!.Value.Values.Should().Contain("already exists");
		failure.Headers["x-request-id"]!.Value.Values.Should().ContainSingle().Which.Should().Be("req-1");
	}

	[Fact]
	public void WhenConvertingFailureRestResponseWithValidationExceptionThenShouldExtractValidationErrors()
	{
		// Arrange
		ValidationException exception = new(
			new ValidationResult("Name is required.", ["Name"]),
			null,
			null);

		RestResponse response = new()
		{
			StatusCode = HttpStatusCode.BadRequest,
			Headers = ElementCollection.Empty,
			Version = HttpVersion.Version20,
			Exception = exception
		};

		// Act
		var result = response.ToResult();

		// Assert
		result.Should().BeOfType<FailureResult>();
		var failure = (FailureResult)result;
		failure.StatusCode.Should().Be(HttpStatusCode.BadRequest);
		failure.Errors["Name"]!.Value.Values.Should().Contain("Name is required.");
	}

	[Fact]
	public void WhenConvertingSuccessfulGenericRestResponseThenShouldReturnSuccessResultWithValue()
	{
		// Arrange
		RestResponse<int> response = new()
		{
			StatusCode = HttpStatusCode.Accepted,
			Headers = ElementCollection.With("x-next", "42"),
			Version = HttpVersion.Version20,
			Result = 42
		};

		// Act
		var result = response.ToResult<int>();

		// Assert
		result.Should().BeOfType<SuccessResult<int>>();
		var success = (SuccessResult<int>)result;
		success.StatusCode.Should().Be(HttpStatusCode.Accepted);
		success.Value.Should().Be(42);
		success.Headers["x-next"]!.Value.Values.Should().ContainSingle().Which.Should().Be("42");
	}

	[Fact]
	public void WhenConvertingFailedGenericRestResponseThenShouldReturnFailureResultWithErrors()
	{
		// Arrange
		Exception exception = new InvalidOperationException("""
			Response status code does not indicate success: 422 (Unprocessable Entity). {
			  "status": 422,
			  "title": "Validation Error",
			  "detail": "Invalid payload",
			  "errors": {
				"Email": [ "Invalid format" ]
			  }
			}
			""");

		RestResponse<string> response = new()
		{
			StatusCode = (HttpStatusCode)422,
			Headers = ElementCollection.Empty,
			Version = HttpVersion.Version20,
			Result = default,
			Exception = exception
		};

		// Act
		var result = response.ToResult<string>();

		// Assert
		result.Should().BeOfType<FailureResult<string>>();
		var failure = (FailureResult<string>)result;
		failure.StatusCode.Should().Be((HttpStatusCode)422);
		failure.Errors["Email"]!.Value.Values.Should().Contain("Invalid format");
		failure.Exception.Should().BeSameAs(exception);
	}

	[Fact]
	public void WhenConvertingNullRestResponseThenShouldThrowArgumentNullException()
	{
		// Arrange
		RestResponse? response = null;

		// Act
		Action act = () => _ = response!.ToResult();

		// Assert
		act.Should().Throw<ArgumentNullException>();
	}

	[Fact]
	public void WhenConvertingNullGenericRestResponseThenShouldThrowArgumentNullException()
	{
		// Arrange
		RestResponse<string>? response = null;

		// Act
		Action act = () => _ = response!.ToResult<string>();

		// Assert
		act.Should().Throw<ArgumentNullException>();
	}
}
