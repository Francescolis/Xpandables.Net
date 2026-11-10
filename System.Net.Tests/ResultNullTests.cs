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
using System.Net;
using System.Results;

namespace System.Tests;

/// <summary>A null value converted implicitly is a 404, never a 200 success; an explicit Success(null) is a success
/// without a value.</summary>
public sealed class ResultNullTests
{
	[Fact] // defect: the implicit conversion turned null into a 200 success
	public void ImplicitConversion_FromNull_IsNotFound()
	{
		Result<string> result = (string?)null;

		Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
		Assert.True(result.IsFailure);
		Assert.False(result.TryGetValue<string>(out _));
	}

	[Fact]
	public void ImplicitConversion_FromAValue_IsASuccessCarryingIt()
	{
		Result<string> result = "hello";

		Assert.Equal(HttpStatusCode.OK, result.StatusCode);
		Assert.Equal("hello", result.Value);
	}

	[Fact] // an explicit Success(null) is a success without a value
	public void Success_Null_IsASuccessWithoutAValue()
	{
		Result<string> result = Result.Success<string>(null);

		Assert.Equal(HttpStatusCode.OK, result.StatusCode);
		Assert.Null(result.GetObjectValue());
		Assert.False(result.TryGetValue<string>(out _));
	}

	[Fact]
	public void Success_DefaultValueType_IsASuccessCarryingIt()
	{
		Result<int> result = Result.Success(0);

		Assert.True(result.TryGetValue(out int value));
		Assert.Equal(0, value);
	}

	[Fact] // defect: NoContent<int>() carried a boxed 0, written as a body on a 204
	public void NoContent_CarriesNoValue()
	{
		Result<int> result = Result.NoContent<int>();

		Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
		Assert.Null(result.GetObjectValue());
		Assert.False(result.TryGetValue<int>(out _));
	}

	[Fact]
	public void NotFound_WithoutAnError_IsA404CarryingNoValue()
	{
		Result<string> result = Result.NotFound<string>();

		Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
		Assert.False(result.HasErrors);
		Assert.Null(result.GetObjectValue());
	}

	[Fact] // Try wraps any function: a null return is a success without a value
	public void Try_FuncReturningNull_IsASuccessWithoutAValue()
	{
		Func<string?> func = static () => null;

		Result<string?> result = func.Try();

		Assert.Equal(HttpStatusCode.OK, result.StatusCode);
		Assert.Null(result.GetObjectValue());
		Assert.Null(result.Exception);
	}

	[Fact]
	public async Task TryAsync_TaskReturningNull_IsASuccessWithoutAValue()
	{
		Result<string?> result = await Task.FromResult<string?>(null).TryAsync();

		Assert.Equal(HttpStatusCode.OK, result.StatusCode);
		Assert.Null(result.Exception);
	}
}
