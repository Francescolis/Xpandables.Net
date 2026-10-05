using System.Collections;
using System.Collections.ObjectModel;
using System.Net.Http.Headers;

using static System.Rests.RestSettings;

namespace System.Rests.Benchmarks;

// One request per attribute and per value or body interface, each completed by the RestRequestGenerator.

[RestPut("/items/{id}", Location = RestSettings.Location.Path | RestSettings.Location.Body, IsSecured = false)]
public sealed partial record PutItemRequest(int Id, string Name) : IRestRequest, IRestPathString, IRestString
{
	public IDictionary<string, string> GetPathString() =>
		new Dictionary<string, string> { ["id"] = Id.ToString(Globalization.CultureInfo.InvariantCulture) };
}

[RestDelete("/items/{id}", Location = RestSettings.Location.Path, IsSecured = false)]
public sealed partial record DeleteItemRequest(int Id) : IRestRequest, IRestPathString
{
	public IDictionary<string, string> GetPathString() =>
		new Dictionary<string, string> { ["id"] = Id.ToString(Globalization.CultureInfo.InvariantCulture) };
}

[RestPatch("/items/{id}", Location = RestSettings.Location.Path | RestSettings.Location.Body, IsSecured = false)]
public sealed partial class PatchItemRequest(int id) : IRestRequest, IRestPathString, IRestPatch
{
	public Collection<IPatchOperation> PatchOperations { get; } = [Patch.Replace("/name", "Jane"), Patch.Test("/version", 2)];

	public IDictionary<string, string> GetPathString() =>
		new Dictionary<string, string> { ["id"] = id.ToString(Globalization.CultureInfo.InvariantCulture) };
}

[RestHead("/items")]
public sealed partial record HeadItemsRequest : IRestRequest;

[RestOptions("/items")]
public sealed partial record OptionsItemsRequest : IRestRequest;

[RestTrace("/items")]
public sealed partial record TraceItemsRequest : IRestRequest;

[RestConnect("/items")]
public sealed partial record ConnectItemsRequest : IRestRequest;

[RestGet("/items", Location = RestSettings.Location.Header)]
public sealed partial record HeaderItemsRequest : IRestRequest, IRestHeader
{
	public IReadOnlyCollection<ElementEntry> GetHeaders() => [new ElementEntry("X-Tenant", "acme"), new ElementEntry("X-Trace", "t-1")];
}

[RestGet("/items", Location = RestSettings.Location.Cookie)]
public sealed partial record CookieItemsRequest : IRestRequest, IRestCookie
{
	public IDictionary<string, object?> GetCookieHeaderValue() => new Dictionary<string, object?> { ["session"] = "abc", ["theme"] = "dark" };
}

[RestGet("/items", Location = RestSettings.Location.BasicAuth)]
public sealed partial record BasicAuthItemsRequest : IRestRequest, IRestBasicAuthentication
{
	public AuthenticationHeaderValue GetAuthenticationHeaderValue() => new("Basic", "dXNlcjpwYXNz");
}

[RestPost("/items", BodyFormat = RestSettings.BodyFormat.ByteArray, ContentType = "application/octet-stream", IsSecured = false)]
public sealed partial record BytesItemsRequest : IRestRequest, IRestByteArray
{
	public ByteArrayContent GetByteArrayContent() => new(AttributePayloads.Bytes);
}

[RestPost("/items", BodyFormat = RestSettings.BodyFormat.Stream, ContentType = "application/octet-stream", IsSecured = false)]
public sealed partial record StreamItemsRequest : IRestRequest, IRestStream
{
	public StreamContent GetStreamContent() => new(new MemoryStream(AttributePayloads.Bytes, writable: false));
}

[RestPost("/items", BodyFormat = RestSettings.BodyFormat.FormUrlEncoded, ContentType = "application/x-www-form-urlencoded", IsSecured = false)]
public sealed partial record FormItemsRequest : IRestRequest, IRestFormUrlEncoded
{
	public FormUrlEncodedContent GetFormUrlEncodedContent() => new(AttributePayloads.Form);
}

[RestPost("/items", BodyFormat = RestSettings.BodyFormat.Multipart, ContentType = "multipart/form-data", IsSecured = false)]
public sealed partial record MultipartItemsRequest : IRestRequest, IRestMultipart
{
	public MultipartFormDataContent GetMultipartContent() => AttributePayloads.Multipart();
}

internal static class AttributePayloads
{
	public static readonly byte[] Bytes = [.. Enumerable.Range(0, 256).Select(i => (byte)i)];

	public static readonly KeyValuePair<string, string>[] Form = [new("name", "Jane"), new("email", "jane@example.com")];

	public static MultipartFormDataContent Multipart() => new("bench-boundary")
	{
		{ new StringContent("Jane"), "name" },
		{ new ByteArrayContent(Bytes), "file", "file.bin" },
	};
}
