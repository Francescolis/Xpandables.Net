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
using System.Text;

namespace System.Rests.Tests;

/// <summary>
/// The result of a request that declares its result type is composed with that type: the typed response is that result,
/// not a copy.
/// </summary>
public sealed partial class RestTypedResultTests
{
	private static IRestClient Client() => RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler((_, _) =>
		Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
		{
			Content = new StringContent("""{"Id":42}""", Encoding.UTF8, "application/json"),
		})));

	[Fact]
	public async Task TypedResponse_IsTheComposedResult()
	{
		using RestResponse response = await Client().SendAsync(new GetRowRequest());

		Result<Row> composed = Assert.IsType<Result<Row>>(response.Result);
		using RestResponse<Row> typed = response.ToRestResponse<Row>();

		Assert.Same(composed, typed.Result);
		Assert.Equal(42, typed.Result.Value!.Id);
	}

	[Fact]
	public async Task ConversionToAnotherType_KeepsTheStatusAndDropsTheValue()
	{
		using RestResponse response = await Client().SendAsync(new GetRowRequest());

		using RestResponse<string> other = response.ToRestResponse<string>();

		Assert.Equal(HttpStatusCode.OK, other.Result.StatusCode);
		Assert.Null(other.Result.Value);
	}

	[Fact]
	public async Task BuiltRequest_IsComposedWithItsType()
	{
		IRestRequest request = RestRequestBuilder.Create<Row>().Get("/rows/1").Build();

		using RestResponse response = await Client().SendAsync(request);

		Assert.Equal(42, Assert.IsType<Result<Row>>(response.Result).Value!.Id);
	}

	[Fact]
	public async Task ValueOfAnotherDeclaredType_IsKept()
	{
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler((_, _) =>
			Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new StringContent("""["a","b"]""", Encoding.UTF8, "application/json"),
			})));

		using RestResponse response = await client.SendAsync(new OtherTypeRequest());

		Assert.Equal(["a", "b"], Assert.IsType<string[]>(response.Result.GetObjectValue()));
	}

	[RestGet("/rows/1")]
	private sealed partial class GetRowRequest : IRestRequestResult<Row>;

	// Declares a result type other than its TResult: the value read is of that type.
	[RestGet("/names")]
	private sealed partial class OtherTypeRequest : IRestRequestResult<Row>
	{
		Type IRestRequestResult.ResultType => typeof(string[]);
	}
}
