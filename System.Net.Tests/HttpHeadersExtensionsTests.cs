using System.Collections;

using Microsoft.Extensions.Primitives;

namespace System.Net.Tests;

public sealed class HttpHeadersExtensionsTests
{
	[Fact] // System.Rests R2: headers are copied as received, without the parse the validated view runs
	public void ToElementCollection_KeepsRawValues()
	{
		using var response = new HttpResponseMessage();
		response.Headers.TryAddWithoutValidation("Cache-Control", "no-store,no-cache");
		response.Headers.TryAddWithoutValidation("X-Multi", ["a", "b"]);

		ElementCollection headers = response.Headers.ToElementCollection();

		Assert.Equal(new StringValues("no-store,no-cache"), headers.GetStringValues("Cache-Control"));
		Assert.Equal(new StringValues(["a", "b"]), headers.GetStringValues("X-Multi"));
	}
}
