using System.Collections;
using System.Net;
using System.Results;
using System.Text;

namespace System.Net.Tests;

/// <summary>
/// Problem details read in one pass over their UTF-8 bytes: every member, at the cost of what the result keeps.
/// </summary>
public sealed class ProblemDetailsReadTests
{
	private const string Problem =
		"""{"type":"https://httpstatuses.io/409","title":"Conflict","status":409,"detail":"The name is taken.","errors":{"name":["taken"],"email":["invalid"]}}""";

	private static string Values(Result result, bool errors, string key) =>
		(errors ? result.Errors : result.Extensions)[key]!.Values.ToString();

	[Fact]
	public void KnownMembers_AreRead()
	{
		Result result = """{"type":"https://httpstatuses.io/409","title":"Conflict","status":409,"detail":"The name is taken.","errors":{"name":["taken"],"email":["invalid"]},"instance":"/orders/7"}""".ToResult();

		Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
		Assert.Equal("Conflict", result.Title);
		Assert.Equal("The name is taken.", result.Detail);
		Assert.Equal("/orders/7", result.Location!.OriginalString);
		Assert.Equal("taken", Values(result, errors: true, "name"));
		Assert.Equal("invalid", Values(result, errors: true, "email"));
		Assert.False(result.HasExtensions);
	}

	[Fact]
	public void Extensions_KeepEveryKindOfValue_NonStringsAsTheirJson()
	{
		Result result = """{"status":400,"n":12.5,"b":true,"o":{"a":[1, "x"]},"s":"text","blank":" ","none":null,"list":["a",2,null,{"k":1}]}""".ToResult();

		Assert.Equal("12.5", Values(result, errors: false, "n"));
		Assert.Equal("true", Values(result, errors: false, "b"));
		Assert.Equal("""{"a":[1, "x"]}""", Values(result, errors: false, "o"));
		Assert.Equal("text", Values(result, errors: false, "s"));
		Assert.False(result.Extensions.ContainsKey("blank"));
		Assert.False(result.Extensions.ContainsKey("none"));
		Assert.Equal("""a,2,null,{"k":1}""", Values(result, errors: false, "list"));
	}

	[Fact]
	public void Errors_KeepTheirStrings_OtherValuesSkipped()
	{
		Result result = """{"status":422,"errors":{"a":"one","b":["x",1,"y"],"c":5,"d":[2],"e":" "}}""".ToResult();

		Assert.Equal(HttpStatusCode.UnprocessableContent, result.StatusCode);
		Assert.Equal("one", Values(result, errors: true, "a"));
		Assert.Equal("x,y", Values(result, errors: true, "b"));
		Assert.False(result.Errors.ContainsKey("c"));
		Assert.False(result.Errors.ContainsKey("d"));
		Assert.False(result.Errors.ContainsKey("e"));
	}

	[Fact]
	public void ExactNames_WinOverOtherCasings_EscapedNamesRead()
	{
		Result result = """{"TITLE":"first","title":"exact","Detail":"d","DETAIL":"other","Status":"409","x-y":"z"}""".ToResult();

		Assert.Equal("exact", result.Title);
		Assert.Equal("d", result.Detail);
		Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
		Assert.Equal("z", Values(result, errors: false, "x-y"));
	}

	[Theory]
	[InlineData("Response status code does not indicate success: 404 (Not Found). {\"title\":\"Missing\"}", HttpStatusCode.NotFound, "Missing")]
	[InlineData("{\"title\":\"t\",\"status\":999}", HttpStatusCode.BadRequest, "t")]
	public void Status_FromTheMessagePrefix_OrBadRequest(string message, HttpStatusCode status, string title)
	{
		Result result = message.ToResult();

		Assert.Equal(status, result.StatusCode);
		Assert.Equal(title, result.Title);
	}

	[Theory]
	[InlineData("""{"title":"t",}""")]
	[InlineData("""["not","an","object"]""")]
	[InlineData("plain text")]
	public void NotProblemDetails_IsTheDefaultFailure(string message)
	{
		Result result = message.ToResult();

		Assert.True(result.IsFailure);
		Assert.NotEqual("t", result.Title);
	}

	[Fact] // a lone surrogate is not UTF-16: not problem details
	public void InvalidText_IsTheDefaultFailure()
	{
		Result lone = ("{\"title\":\"t" + '\ud800' + "x\"}").ToResult();

		// The default failure: the message as its title, not the title read with a replacement character.
		Assert.StartsWith("{", lone.Title, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData("{\"\\u017Ftatus\":409}")]
	[InlineData("{\"\u017Ftatus\":409}")]
	public void NonAsciiLookalikes_AreNotKnownNames(string json)
	{
		Result result = json.ToResult();

		Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
		Assert.True(result.HasExtensions);
	}

	[Fact]
	public void Reading_CostsWhatTheResultKeeps()
	{
		long least = long.MaxValue;
		for (int round = 0; round < 5; round++)
		{
			long before = GC.GetAllocatedBytesForCurrentThread();
			_ = Problem.ToResult();
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
		}

		Assert.InRange(least, 1, 800);
	}

	[Fact]
	public void UnclosedBraces_AreScannedOnce()
	{
		string message = "x" + new string('{', 20_000);
		_ = message.ToErrors();

		long before = GC.GetAllocatedBytesForCurrentThread();
		ElementCollection errors = message.ToErrors();
		long cost = GC.GetAllocatedBytesForCurrentThread() - before;

		Assert.True(errors.IsEmpty);
		Assert.InRange(cost, 0, 1_000_000);
	}

	[Fact]
	public void EmbeddedProblem_AfterAnUnclosedBrace_IsFound()
	{
		ElementCollection errors = """Failed { see {"errors":{"name":"taken"}}""".ToErrors();

		Assert.Equal("taken", errors["name"]!.Values.ToString());
	}

	[Fact]
	public void EmbeddedProblem_AfterAStrayBraceOpeningAString_IsFound()
	{
		ElementCollection errors = """Unexpected character "{" at position 3; response: {"errors":{"x":["y"]}}""".ToErrors();

		Assert.Equal("y", errors["x"]!.Values.ToString());
	}

	[Fact]
	public void StrayBracesOpeningStrings_AreScannedABoundedNumberOfTimes()
	{
		string message = "x" + string.Concat(Enumerable.Repeat("{\"", 20_000));
		_ = message.ToErrors();

		long before = GC.GetAllocatedBytesForCurrentThread();
		ElementCollection errors = message.ToErrors();
		long cost = GC.GetAllocatedBytesForCurrentThread() - before;

		Assert.True(errors.IsEmpty);
		Assert.InRange(cost, 0, 1_000_000);
	}

	[Fact]
	public void Utf8ProblemDetails_ReadsLikeTheString()
	{
		const string json = """{"type":"https://httpstatuses.io/409","title":"Conflit","status":409,"detail":"Déjà payé","errors":{"Amount":["Montant épuisé"]},"MissingAmount":"12.50"}""";

		Result fromBytes = ((ReadOnlySpan<byte>)Text.Encoding.UTF8.GetBytes(json)).ToResult();
		Result fromString = json.ToResult();

		Assert.Equal(fromString.StatusCode, fromBytes.StatusCode);
		Assert.Equal("Conflit", fromBytes.Title);
		Assert.Equal("Déjà payé", fromBytes.Detail);
		Assert.Equal(fromString.Errors, fromBytes.Errors);
		Assert.Equal(fromString.Extensions, fromBytes.Extensions);
	}

	[Fact]
	public void Utf8PlainText_IsTheFailureMessage()
	{
		Result result = ((ReadOnlySpan<byte>)"Service indisponible"u8).ToResult();

		Assert.Equal("Service indisponible".ToResult(), result);
	}

	[Theory]
	[InlineData(" \r\n{\"title\":\"T\",\"status\":409,\"detail\":\"D\"}")]
	[InlineData("\uFEFF{\"title\":\"T\",\"status\":409,\"detail\":\"D\"}")]
	[InlineData("{\"title\":\"T\",\"status\":409,\"instance\":\"/orders/7\",\"errors\":{\"a\":[\"b\"]},\"x\":1}")]
	[InlineData("{oops")]
	[InlineData("plain text")]
	public void Utf8Content_ReadsLikeTheStringContent(string text)
	{
		// The string path reads the BOM as text (ReadAsStringAsync strips it before it gets there), so it is compared without.
		string expectedText = text.TrimStart('\uFEFF');
		Result fromBytes = ((ReadOnlySpan<byte>)Encoding.UTF8.GetBytes(text)).ToResult();
		Result fromString = expectedText.ToResult();

		Assert.Equal(fromString.StatusCode, fromBytes.StatusCode);
		Assert.Equal(fromString.Title, fromBytes.Title);
		Assert.Equal(fromString.Detail, fromBytes.Detail);
		Assert.Equal(fromString.Location, fromBytes.Location);
		Assert.Equal(fromString.Errors, fromBytes.Errors);
		Assert.Equal(fromString.Extensions, fromBytes.Extensions);
	}

	[Fact]
	public void Utf8Content_WithAStatusPrefix_IsTheFailureMessage()
	{
		// Only the string overload reads a "400: {...}" prefix; bytes that do not start with '{' are text, like the string
		// of those bytes (the prefix is then read by the string overload).
		const string text = """409: {"title":"T","status":409}""";

		Result fromBytes = ((ReadOnlySpan<byte>)Encoding.UTF8.GetBytes(text)).ToResult();

		Assert.Equal(text.ToResult().StatusCode, fromBytes.StatusCode);
		Assert.Equal(text.ToResult().Title, fromBytes.Title);
	}

	[Fact]
	public void InvalidUtf8_IsTheDecodedTextFailureMessage()
	{
		byte[] bytes = [0x48, 0xFF, 0x49];

		Result fromBytes = ((ReadOnlySpan<byte>)bytes).ToResult();

		Assert.Equal(Encoding.UTF8.GetString(bytes).ToResult(), fromBytes);
	}
}
