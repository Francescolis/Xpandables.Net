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
using System.Diagnostics.CodeAnalysis;
using System.Net.Mime;

using static System.Rests.RestSettings;

namespace System.Rests;

/// <summary>
/// Specifies REST API metadata for a class or struct, including endpoint path, HTTP method, data format, and
/// authorization requirements.
/// </summary>
/// <remarks>Apply this attribute to a class or struct to define how it should be mapped to a RESTful endpoint.
/// The attribute allows configuration of the request path, HTTP method, body format, content types, and
/// security settings. When <see cref="IsSecured"/> is <see langword="true"/>, the client's
/// <see cref="IRestTokenProvider"/> supplies the authorization header. This attribute is typically used in conjunction
/// with a REST client or framework that interprets these settings to construct and send HTTP requests. Immutable: the
/// generated builder returns one shared instance per request type.</remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = true)]
[SuppressMessage("Performance", "CA1813:Avoid unsealed attributes", Justification = "The base of RestGet/RestPost/... and of the attributes IRestAttributeBuilder implementations return; it cannot be sealed.")]
public class RestAttribute : Attribute
{
    /// <summary>
    /// Gets or sets the Uri path. The default value is "/".
    /// </summary>
    public string Path { get; init; } = "/";

    /// <summary>
    /// Gets or sets the location of data.
    /// The default value is <see cref="Location.Body" />.
    /// </summary>
    public Location Location { get; init; } = Location.Body;

    /// <summary>
    /// Gets or sets the method name.
    /// The default value is <see cref="Method.POST" />.
    /// </summary>
    public Method Method { get; init; } = Method.POST;

    /// <summary>
    /// Gets or sets the body format for data.
    /// The default value is <see cref="BodyFormat.String" />.
    /// </summary>
    public BodyFormat BodyFormat { get; init; } = BodyFormat.String;

    /// <summary>
    /// Gets or sets the compression of the request body.
    /// The default value is <see cref="ContentEncoding.None" />.
    /// </summary>
    /// <remarks>The composed body is wrapped in the .NET compressed content of the encoding (fastest level), which sets
    /// <c>Content-Encoding</c> and compresses as the request is sent; the content type is kept. A compressed body is
    /// sent again by a retry when its uncompressed body can be, and the request body is logged uncompressed. Set it only
    /// for a server that accepts the encoding.</remarks>
    public ContentEncoding ContentEncoding { get; init; } = ContentEncoding.None;

    /// <summary>
    /// Gets or sets the content type.
    /// The default value is <c>application/json</c>.
    /// </summary>
    public string ContentType { get; init; } = MediaTypeNames.Application.Json;

    /// <summary>
    /// Gets or sets the accept content.
    /// The default value is <c>application/json</c>.
    /// </summary>
    public string Accept { get; init; } = MediaTypeNames.Application.Json;

    /// <summary>
    /// Gets the value indicating whether the request needs authorization.
    /// The default value is <see langword="false" /> (<see langword="true" /> for <see cref="RestPostAttribute"/>,
    /// <see cref="RestPutAttribute"/>, <see cref="RestDeleteAttribute"/> and <see cref="RestPatchAttribute"/>).
    /// </summary>
    /// <remarks>A secured request that carries no <c>Authorization</c> header of its own is flagged in its
    /// <see cref="HttpRequestMessage.Options"/> with <see cref="Scheme"/>; the client's
    /// <see cref="IRestTokenProvider"/> (registered with <c>AddXRestTokenProvider</c>) then writes the header. Without
    /// a token provider the message goes out as it is, and the <see cref="HttpClient.DefaultRequestHeaders"/> apply.
    /// Credentials the request carries (<see cref="IRestBasicAuthentication"/>, <c>RequiresAuthentication</c>, an
    /// interceptor) are sent as given.</remarks>
    public bool IsSecured { get; init; }

    /// <summary>
    /// Gets or sets the authorization scheme of a secured request, passed to the token provider
    /// (<see cref="RestTokenContext.Scheme"/>). The default value is "Bearer".
    /// </summary>
    public string Scheme { get; init; } = "Bearer";
}

/// <summary>
/// Specifies that a REST request is sent as an HTTP POST request to the specified URI path.
/// </summary>
/// <remarks>Apply this attribute to a request class or struct. The attribute sets the HTTP method to POST and marks the
/// request as secured by default (<see cref="RestAttribute.IsSecured"/>). This method is typically used for resource
/// creation or actions that modify server state.</remarks>
public sealed class RestPostAttribute : RestAttribute
{
    /// <summary>
    /// Initializes the default instance of <see cref="RestPostAttribute" />.
    /// </summary>
    /// <param name="path">The Uri path.</param>
    public RestPostAttribute(string path)
    {
        Path = path;
        Method = Method.POST;
        IsSecured = true;
    }
}

/// <summary>
/// Specifies that a REST request is sent as an HTTP GET request to the specified URI path.
/// </summary>
/// <remarks>Apply this attribute to a request class or struct. Its <see cref="RestAttribute.Location"/> is
/// <see cref="RestSettings.Location.Query"/> by default: the request parameters are sent as query string values
/// (<see cref="IRestQueryString"/>).</remarks>
public sealed class RestGetAttribute : RestAttribute
{
    /// <summary>
    /// Initializes the default instance of <see cref="RestGetAttribute" />.
    /// </summary>
    /// <param name="path">The Uri path.</param>
    public RestGetAttribute(string path)
    {
        Path = path;
        Method = Method.GET;
        Location = Location.Query;
    }
}

/// <summary>
/// Specifies that a REST request is sent as an HTTP PUT request to the specified URI path.
/// </summary>
/// <remarks>Apply this attribute to a request class or struct. This attribute also marks the request as secured by
/// default (<see cref="RestAttribute.IsSecured"/>).</remarks>
public sealed class RestPutAttribute : RestAttribute
{
    /// <summary>
    /// Initializes the default instance of <see cref="RestPutAttribute" />.
    /// </summary>
    /// <param name="path">The Uri path.</param>
    public RestPutAttribute(string path)
    {
        Path = path;
        Method = Method.PUT;
        IsSecured = true;
    }
}

/// <summary>
/// Specifies that a REST request is sent as an HTTP DELETE request to the specified URI path.
/// </summary>
/// <remarks>Apply this attribute to a request class or struct. The request will be secured by default
/// (<see cref="RestAttribute.IsSecured"/>).</remarks>
public sealed class RestDeleteAttribute : RestAttribute
{
    /// <summary>
    /// Initializes the default instance of <see cref="RestDeleteAttribute" />.
    /// </summary>
    /// <param name="path">The Uri path.</param>
    public RestDeleteAttribute(string path)
    {
        Path = path;
        Method = Method.DELETE;
        IsSecured = true;
    }
}

/// <summary>
/// Specifies that a REST request is sent as an HTTP PATCH request to the specified URI path.
/// </summary>
/// <remarks>Apply this attribute to a request class or struct, typically an <see cref="IRestPatch"/>. The request is
/// secured by default (<see cref="RestAttribute.IsSecured"/>), and its content type is
/// <c>application/json-patch+json</c> (RFC 6902).</remarks>
public sealed class RestPatchAttribute : RestAttribute
{
    /// <summary>
    /// Initializes the default instance of <see cref="RestPatchAttribute" />.
    /// </summary>
    /// <param name="path">The Uri path.</param>
    public RestPatchAttribute(string path)
    {
        Path = path;
        Method = Method.PATCH;
        IsSecured = true;
        ContentType = MediaTypeNames.Application.JsonPatch;
    }
}

/// <summary>
/// Specifies that a REST request is sent as an HTTP HEAD request to the specified URI path.
/// </summary>
/// <remarks>Apply this attribute to a request class or struct. The HEAD method is used to retrieve metadata about a
/// resource without returning the resource body.</remarks>
public sealed class RestHeadAttribute : RestAttribute
{
    /// <summary>
    /// Initializes the default instance of <see cref="RestHeadAttribute" />.
    /// </summary>
    /// <param name="path">The Uri path.</param>
    public RestHeadAttribute(string path)
    {
        Path = path;
        Method = Method.HEAD;
    }
}

/// <summary>
/// Specifies that a REST request is sent as an HTTP OPTIONS request to the specified URI path.
/// </summary>
public sealed class RestOptionsAttribute : RestAttribute
{
    /// <summary>
    /// Initializes the default instance of <see cref="RestOptionsAttribute" />.
    /// </summary>
    /// <param name="path">The Uri path.</param>
    public RestOptionsAttribute(string path)
    {
        Path = path;
        Method = Method.OPTIONS;
    }
}

/// <summary>
/// Specifies that a REST request is sent as an HTTP TRACE request to the specified URI path.
/// </summary>
public sealed class RestTraceAttribute : RestAttribute
{
    /// <summary>
    /// Initializes the default instance of <see cref="RestTraceAttribute" />.
    /// </summary>
    /// <param name="path">The Uri path.</param>
    public RestTraceAttribute(string path)
    {
        Path = path;
        Method = Method.TRACE;
    }
}

/// <summary>
/// Specifies that a REST request is sent as an HTTP CONNECT request to the specified URI path.
/// </summary>
public sealed class RestConnectAttribute : RestAttribute
{
    /// <summary>
    /// Initializes the default instance of <see cref="RestConnectAttribute" />.
    /// </summary>
    /// <param name="path">The Uri path.</param>
    public RestConnectAttribute(string path)
    {
        Path = path;
        Method = Method.CONNECT;
    }
}