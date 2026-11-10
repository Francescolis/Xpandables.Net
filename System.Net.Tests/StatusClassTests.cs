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

/// <summary>A failure is a 4xx or a 5xx; 1xx to 3xx are not.</summary>
public sealed class StatusClassTests
{
	[Theory] // defect: a 3xx was a failure
	[InlineData(100, false)]
	[InlineData(200, false)]
	[InlineData(204, false)]
	[InlineData(302, false)]
	[InlineData(304, false)]
	[InlineData(399, false)]
	[InlineData(400, true)]
	[InlineData(404, true)]
	[InlineData(499, true)]
	[InlineData(500, true)]
	[InlineData(599, true)]
	public void IsFailure_Is4xxAnd5xx(int status, bool failure)
	{
		Assert.Equal(failure, ((HttpStatusCode)status).IsFailure);
		Assert.Equal(failure, new Result { StatusCode = (HttpStatusCode)status }.IsFailure);
	}

	[Theory]
	[InlineData(100, true)]
	[InlineData(200, true)]
	[InlineData(302, true)]
	[InlineData(399, true)]
	[InlineData(400, false)]
	[InlineData(599, false)]
	public void EnsureFailure_ThrowsUnlessFourOrFiveHundreds(int status, bool throws)
	{
		HttpStatusCode code = (HttpStatusCode)status;
		Action ensure = () => code.EnsureFailure();

		if (throws)
		{
			Assert.Throws<InvalidOperationException>(ensure);
		}
		else
		{
			ensure();
		}
	}

	[Fact]
	public void EnsureSuccess_Redirect_DoesNotThrow() => HttpStatusCode.Found.EnsureSuccess();

	[Fact]
	public void ResultException_OfARedirect_Throws() =>
		Assert.Throws<InvalidOperationException>(() => new ResultException(Result.Success(HttpStatusCode.Found)));
}
