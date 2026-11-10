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

/// <summary>The failure wins a merge, then the higher failure.</summary>
public sealed class ResultMergeTests
{
	[Fact] // defect: Success().Merge(failure) kept the receiver's 200
	public void SuccessMergedWithAFailure_IsTheFailure()
	{
		Result merged = Result.Success().Merge(Result.Conflict("email", "taken").WithTitle("Taken"));

		Assert.Equal(HttpStatusCode.Conflict, merged.StatusCode);
		Assert.True(merged.IsFailure);
		Assert.Equal("Taken", merged.Title);
		Assert.True(merged.Errors.ContainsKey("email"));
	}

	[Theory]
	[InlineData(HttpStatusCode.BadRequest, HttpStatusCode.Conflict, HttpStatusCode.Conflict)]
	[InlineData(HttpStatusCode.Conflict, HttpStatusCode.BadRequest, HttpStatusCode.Conflict)]
	[InlineData(HttpStatusCode.InternalServerError, HttpStatusCode.NotFound, HttpStatusCode.InternalServerError)]
	[InlineData(HttpStatusCode.NotFound, HttpStatusCode.OK, HttpStatusCode.NotFound)]
	[InlineData(HttpStatusCode.Created, HttpStatusCode.OK, HttpStatusCode.Created)]
	[InlineData(HttpStatusCode.OK, HttpStatusCode.Found, HttpStatusCode.OK)]
	[InlineData(HttpStatusCode.Found, HttpStatusCode.NotFound, HttpStatusCode.NotFound)]
	public void Status_TheFailureWins_ThenTheHigherFailure(HttpStatusCode receiver, HttpStatusCode other, HttpStatusCode expected) =>
		Assert.Equal(expected, new Result { StatusCode = receiver }.Merge(new Result { StatusCode = other }).StatusCode);

	[Fact]
	public void TitleAndDetail_FollowTheStatusKept()
	{
		Result receiver = Result.Failure(HttpStatusCode.Conflict).WithTitle("Conflict title").WithDetail("Conflict detail");
		Result other = Result.Failure(HttpStatusCode.BadRequest).WithTitle("Bad title").WithDetail("Bad detail");

		Result merged = receiver.Merge(other);

		Assert.Equal("Conflict title", merged.Title);
		Assert.Equal("Conflict detail", merged.Detail);
	}

	[Fact] // a title describes its status: the 400's title is not put on the 409 that wins
	public void WinningFailureWithoutTitle_DoesNotTakeTheOthersTitle()
	{
		Result merged = Result.Failure(HttpStatusCode.BadRequest).WithTitle("Bad title")
			.Merge(Result.Failure(HttpStatusCode.Conflict));

		Assert.Equal(HttpStatusCode.Conflict, merged.StatusCode);
		Assert.Null(merged.Title);
	}

	[Fact]
	public void NonFailureOther_TheReceiversTitleAndDetailAreKept()
	{
		Result merged = Result.Failure(HttpStatusCode.NotFound).WithTitle("Missing").WithDetail("Missing detail")
			.Merge(new Result { StatusCode = HttpStatusCode.OK }.WithTitle("Fine").WithDetail("Fine detail"));

		Assert.Equal(HttpStatusCode.NotFound, merged.StatusCode);
		Assert.Equal("Missing", merged.Title);
		Assert.Equal("Missing detail", merged.Detail);
	}

	[Fact]
	public void SameStatus_TheOthersNonEmptyTitleWins()
	{
		Result merged = Result.Failure().WithTitle("first").Merge(Result.Failure().WithTitle("second"));

		Assert.Equal("second", merged.Title);
	}
}
