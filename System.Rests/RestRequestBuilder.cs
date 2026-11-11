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
using System.Collections;
using System.Net.Http.Headers;
using System.Rests.RequestBuilders;

using static System.Rests.RestSettings;

namespace System.Rests;
/// <summary>Provides a centralized entry point and extension methods for building REST requests using a fluent API.</summary>
/// <remarks>
/// <para>Use the static factory methods (<see cref="Create"/>,
/// <see cref="Create{TResult}"/>, <see cref="CreateStream{TResult}"/>,
/// <see cref="CreateStreamPaged{TResult}"/>) to obtain a builder instance, then chain
/// the extension methods to configure the request, and finally call <c>Build()</c> to produce the
/// immutable request definition.</para>
/// <example>
/// <code>
/// IRestRequest request = RestRequestBuilder.Create()
///     .Get("/api/resource")
///     .WithQueryParameter("page", "1")
///     .RequiresAuthorization()
///     .Build();
/// </code>
/// </example>
/// </remarks>
public static partial class RestRequestBuilder
{
	/// <summary>Creates a new <see cref="RequestBuilder"/> for building a simple <see cref="IRestRequest"/>.</summary>
	/// <returns>A new <see cref="RequestBuilder"/> instance.</returns>
	public static RequestBuilder Create() => new();

	/// <summary>Creates a new <see cref="ResultRequestBuilder{TResult}"/> for building an <see cref="IRestRequestResult{TResult}"/>.</summary>
	/// <typeparam name="TResult">The type of the expected result.</typeparam>
	/// <returns>A new <see cref="ResultRequestBuilder{TResult}"/> instance.</returns>
	public static ResultRequestBuilder<TResult> Create<TResult>() where TResult : notnull => new();

	/// <summary>Creates a new <see cref="StreamRequestBuilder{TResult}"/> for building an <see cref="IRestRequestStream{TResult}"/>.</summary>
	/// <typeparam name="TResult">The type of the streamed result items.</typeparam>
	/// <returns>A new <see cref="StreamRequestBuilder{TResult}"/> instance.</returns>
	public static StreamRequestBuilder<TResult> CreateStream<TResult>() where TResult : notnull => new();

	/// <summary>Creates a new <see cref="StreamPagedRequestBuilder{TResult}"/> for building an <see cref="IRestRequestStreamPaged{TResult}"/>.</summary>
	/// <typeparam name="TResult">The type of the paged streamed result items.</typeparam>
	/// <returns>A new <see cref="StreamPagedRequestBuilder{TResult}"/> instance.</returns>
	public static StreamPagedRequestBuilder<TResult> CreateStreamPaged<TResult>() where TResult : notnull => new();

	/// <summary>Sets the HTTP method to GET and the request URL.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="path">The request path, relative to the client's base address; it may hold {placeholders}.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder Get<TBuilder>(this TBuilder builder, string path)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Method = Method.GET; builder.State.Path = path; return builder; }

	/// <summary>Sets the HTTP method to GET and provides a factory for the request URL, run once per send against the caller's services.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="pathFactory">A factory delegate that produces the request path from the service provider.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder Get<TBuilder>(this TBuilder builder, Func<IServiceProvider, string> pathFactory)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Method = Method.GET; builder.State.PathFactory = pathFactory; return builder; }

	/// <summary>Sets the HTTP method to POST and the request URL.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="path">The request path, relative to the client's base address; it may hold {placeholders}.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder Post<TBuilder>(this TBuilder builder, string path)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Method = Method.POST; builder.State.Path = path; return builder; }

	/// <summary>Sets the HTTP method to POST and provides a factory for the request URL, run once per send against the caller's services.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="pathFactory">A factory delegate that produces the request path from the service provider.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder Post<TBuilder>(this TBuilder builder, Func<IServiceProvider, string> pathFactory)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Method = Method.POST; builder.State.PathFactory = pathFactory; return builder; }

	/// <summary>Sets the HTTP method to PUT and the request URL.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="path">The request path, relative to the client's base address; it may hold {placeholders}.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder Put<TBuilder>(this TBuilder builder, string path)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Method = Method.PUT; builder.State.Path = path; return builder; }

	/// <summary>Sets the HTTP method to PUT and provides a factory for the request URL, run once per send against the caller's services.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="pathFactory">A factory delegate that produces the request path from the service provider.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder Put<TBuilder>(this TBuilder builder, Func<IServiceProvider, string> pathFactory)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Method = Method.PUT; builder.State.PathFactory = pathFactory; return builder; }

	/// <summary>Sets the HTTP method to DELETE and the request URL.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="path">The request path, relative to the client's base address; it may hold {placeholders}.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder Delete<TBuilder>(this TBuilder builder, string path)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Method = Method.DELETE; builder.State.Path = path; return builder; }

	/// <summary>Sets the HTTP method to DELETE and provides a factory for the request URL, run once per send against the caller's services.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="pathFactory">A factory delegate that produces the request path from the service provider.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder Delete<TBuilder>(this TBuilder builder, Func<IServiceProvider, string> pathFactory)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Method = Method.DELETE; builder.State.PathFactory = pathFactory; return builder; }

	/// <summary>Sets the HTTP method to PATCH and the request URL.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="path">The request path, relative to the client's base address; it may hold {placeholders}.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder Patch<TBuilder>(this TBuilder builder, string path)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Method = Method.PATCH; builder.State.Path = path; return builder; }

	/// <summary>Sets the HTTP method to PATCH and provides a factory for the request URL, run once per send against the caller's services.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="pathFactory">A factory delegate that produces the request path from the service provider.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder Patch<TBuilder>(this TBuilder builder, Func<IServiceProvider, string> pathFactory)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Method = Method.PATCH; builder.State.PathFactory = pathFactory; return builder; }

	/// <summary>Sets the HTTP method to HEAD and the request URL.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="path">The request path, relative to the client's base address; it may hold {placeholders}.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder Head<TBuilder>(this TBuilder builder, string path)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Method = Method.HEAD; builder.State.Path = path; return builder; }

	/// <summary>Sets the HTTP method to HEAD and provides a factory for the request URL, run once per send against the caller's services.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="pathFactory">A factory delegate that produces the request path from the service provider.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder Head<TBuilder>(this TBuilder builder, Func<IServiceProvider, string> pathFactory)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Method = Method.HEAD; builder.State.PathFactory = pathFactory; return builder; }

	/// <summary>Sets the HTTP method to OPTIONS and the request URL.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="path">The request path, relative to the client's base address; it may hold {placeholders}.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder Options<TBuilder>(this TBuilder builder, string path)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Method = Method.OPTIONS; builder.State.Path = path; return builder; }

	/// <summary>Sets the HTTP method to OPTIONS and provides a factory for the request URL, run once per send against the caller's services.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="pathFactory">A factory delegate that produces the request path from the service provider.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder Options<TBuilder>(this TBuilder builder, Func<IServiceProvider, string> pathFactory)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Method = Method.OPTIONS; builder.State.PathFactory = pathFactory; return builder; }

	/// <summary>Sets the HTTP method to TRACE and the request URL.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="path">The request path, relative to the client's base address; it may hold {placeholders}.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder Trace<TBuilder>(this TBuilder builder, string path)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Method = Method.TRACE; builder.State.Path = path; return builder; }

	/// <summary>Sets the HTTP method to TRACE and provides a factory for the request URL, run once per send against the caller's services.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="pathFactory">A factory delegate that produces the request path from the service provider.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder Trace<TBuilder>(this TBuilder builder, Func<IServiceProvider, string> pathFactory)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Method = Method.TRACE; builder.State.PathFactory = pathFactory; return builder; }

	/// <summary>Sets the HTTP method to CONNECT and the request URL.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="path">The request path, relative to the client's base address; it may hold {placeholders}.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder Connect<TBuilder>(this TBuilder builder, string path)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Method = Method.CONNECT; builder.State.Path = path; return builder; }

	/// <summary>Sets the HTTP method to CONNECT and provides a factory for the request URL, run once per send against the caller's services.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="pathFactory">A factory delegate that produces the request path from the service provider.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder Connect<TBuilder>(this TBuilder builder, Func<IServiceProvider, string> pathFactory)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Method = Method.CONNECT; builder.State.PathFactory = pathFactory; return builder; }

	/// <summary>Configures the request with an authentication header value.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="header">The authentication header value.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder RequiresAuthentication<TBuilder>(this TBuilder builder, AuthenticationHeaderValue header)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.AuthenticationHeader = header; builder.State.IsSecured = true; return builder; }

	/// <summary>Configures the request with an authentication header value computed once per send against the caller's
	/// services, and marks the request as secured.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="headerFactory">A factory delegate that produces the authentication header from the service provider.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder RequiresAuthentication<TBuilder>(this TBuilder builder, Func<IServiceProvider, AuthenticationHeaderValue> headerFactory)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.AuthenticationFactory = headerFactory; builder.State.IsSecured = true; return builder; }

	/// <summary>Configures the request with an authentication header using the specified scheme and parameter, and marks
	/// the request as secured.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="scheme">The authentication scheme.</param>
	/// <param name="parameter">The authentication parameter.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder RequiresAuthentication<TBuilder>(this TBuilder builder, string scheme, string parameter)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.AuthenticationHeader = new AuthenticationHeaderValue(scheme, parameter); builder.State.IsSecured = true; return builder; }

	/// <summary>Marks the request as requiring authorization.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	/// <remarks>This method sets the <see cref="RestAttribute.IsSecured"/> flag without providing a specific
	/// authentication header. The client's <see cref="IRestTokenProvider"/> (<c>AddXRestTokenProvider</c>) writes the
	/// header at send time; without one the request goes out as it is, and the client's default headers
	/// apply.</remarks>
	public static TBuilder RequiresAuthorization<TBuilder>(this TBuilder builder)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.IsSecured = true; return builder; }

	/// <summary>Sets the headers for the request using an <see cref="ElementCollection"/>.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="headers">The header collection.</param>
	/// <param name="modelName">An optional model name for header serialization.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder WithHeaders<TBuilder>(this TBuilder builder, ElementCollection headers, string? modelName = null)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Headers = headers; builder.State.HeaderModelName = modelName; return builder; }

	/// <summary>Sets the headers for the request using a factory run once per send against the caller's services.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="headersFactory">A factory delegate that produces the header collection from the service provider.</param>
	/// <param name="modelName">An optional model name for header serialization.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder WithHeaders<TBuilder>(this TBuilder builder, Func<IServiceProvider, ElementCollection> headersFactory, string? modelName = null)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.HeadersFactory = headersFactory; builder.State.HeaderModelName = modelName; return builder; }

	/// <summary>Sets a path parameter of the request URL template; a later value for the same name replaces it.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="key">The parameter name.</param>
	/// <param name="value">The parameter value.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder WithPathParameter<TBuilder>(this TBuilder builder, string key, string value)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); (builder.State.PathParameters ??= [])[key] = value; return builder; }

	/// <summary>Adds multiple path parameters to the request URL template.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="parameters">A dictionary of parameter names and values.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder WithPathParameters<TBuilder>(this TBuilder builder, IDictionary<string, string> parameters)
		where TBuilder : RestRequestBuilderBase
	{
		ArgumentNullException.ThrowIfNull(builder);
		ArgumentNullException.ThrowIfNull(parameters);

		builder.State.PathParameters ??= [];
		foreach (KeyValuePair<string, string> kvp in parameters)
		{
			builder.State.PathParameters[kvp.Key] = kvp.Value;
		}
		return builder;
	}

	/// <summary>Sets a query parameter of the request URL; a later value for the same name replaces it.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="key">The parameter name.</param>
	/// <param name="value">The parameter value. A null value omits the parameter.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder WithQueryParameter<TBuilder>(this TBuilder builder, string key, string? value)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); (builder.State.QueryParameters ??= [])[key] = value; return builder; }

	/// <summary>Adds multiple query parameters to the request URL.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="parameters">A dictionary of parameter names and values.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder WithQueryParameters<TBuilder>(this TBuilder builder, IDictionary<string, string?> parameters)
		where TBuilder : RestRequestBuilderBase
	{
		ArgumentNullException.ThrowIfNull(builder);
		ArgumentNullException.ThrowIfNull(parameters);

		builder.State.QueryParameters ??= [];
		foreach (KeyValuePair<string, string?> kvp in parameters)
		{
			builder.State.QueryParameters[kvp.Key] = kvp.Value;
		}
		return builder;
	}

	/// <summary>Sets the request body.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="body">The body object.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <typeparam name="TBody">The body type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder WithBody<TBuilder, TBody>(this TBuilder builder, TBody body)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Body = body; return builder; }

	/// <summary>Sets the Content-Type header for the request.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="contentType">The content type value (e.g., "application/json").</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder WithContentType<TBuilder>(this TBuilder builder, string contentType)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.ContentType = contentType; return builder; }

	/// <summary>Sets the Accept header for the request.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="accept">The accept header value (e.g., "application/json").</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder WithAccept<TBuilder>(this TBuilder builder, string accept)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Accept = accept; return builder; }

	/// <summary>Sets the authentication scheme (defaults to "Bearer").</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="scheme">The authentication scheme.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder WithScheme<TBuilder>(this TBuilder builder, string scheme)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); builder.State.Scheme = scheme; return builder; }

	/// <summary>Sets a cookie of the request; a later value for the same name replaces it.</summary>
	/// <param name="builder">The builder instance.</param>
	/// <param name="key">The cookie name.</param>
	/// <param name="value">The cookie value.</param>
	/// <typeparam name="TBuilder">The builder type.</typeparam>
	/// <returns>The builder instance for chaining.</returns>
	public static TBuilder WithCookie<TBuilder>(this TBuilder builder, string key, object? value)
		where TBuilder : RestRequestBuilderBase
	{ ArgumentNullException.ThrowIfNull(builder); (builder.State.Cookies ??= new Dictionary<string, object?>())[key] = value; return builder; }
}

/// <summary>A builder for constructing simple <see cref="IRestRequest"/> instances.</summary>
public sealed class RequestBuilder : RestRequestBuilderBase
{
	internal RequestBuilder() { }

	/// <summary>Validates the builder state and produces an immutable <see cref="IRestRequest"/>.</summary>
	/// <exception cref="InvalidOperationException">Thrown when the HTTP method or URL has not been specified.</exception>
	/// <returns>An <see cref="IRestRequest"/> configured with the accumulated builder state.</returns>
	public IRestRequest Build() { Validate(); return new RestRequestDefinition(State); }
}

/// <summary>A builder for constructing <see cref="IRestRequestResult{TResult}"/> instances that expect a typed result.</summary>
/// <typeparam name="TResult">The type of the expected result.</typeparam>
public sealed class ResultRequestBuilder<TResult> : RestRequestBuilderBase
	where TResult : notnull
{
	internal ResultRequestBuilder() { }

	/// <summary>Validates the builder state and produces an immutable <see cref="IRestRequestResult{TResult}"/>.</summary>
	/// <exception cref="InvalidOperationException">Thrown when the HTTP method or URL has not been specified.</exception>
	/// <returns>An <see cref="IRestRequestResult{TResult}"/> configured with the accumulated builder state.</returns>
	public IRestRequestResult<TResult> Build() { Validate(); return new RestRequestResultDefinition<TResult>(State); }
}

/// <summary>A builder for constructing <see cref="IRestRequestStream{TResult}"/> instances for streamed responses.</summary>
/// <typeparam name="TResult">The type of the streamed result items.</typeparam>
public sealed class StreamRequestBuilder<TResult> : RestRequestBuilderBase
	where TResult : notnull
{
	internal StreamRequestBuilder() { }

	/// <summary>Validates the builder state and produces an immutable <see cref="IRestRequestStream{TResult}"/>.</summary>
	/// <exception cref="InvalidOperationException">Thrown when the HTTP method or URL has not been specified.</exception>
	/// <returns>An <see cref="IRestRequestStream{TResult}"/> configured with the accumulated builder state.</returns>
	public IRestRequestStream<TResult> Build() { Validate(); return new RestRequestStreamDefinition<TResult>(State); }
}

/// <summary>A builder for constructing <see cref="IRestRequestStreamPaged{TResult}"/> instances for paged streamed responses.</summary>
/// <typeparam name="TResult">The type of the paged streamed result items.</typeparam>
public sealed class StreamPagedRequestBuilder<TResult> : RestRequestBuilderBase
	where TResult : notnull
{
	internal StreamPagedRequestBuilder() { }

	/// <summary>Validates the builder state and produces an immutable <see cref="IRestRequestStreamPaged{TResult}"/>.</summary>
	/// <exception cref="InvalidOperationException">Thrown when the HTTP method or URL has not been specified.</exception>
	/// <returns>An <see cref="IRestRequestStreamPaged{TResult}"/> configured with the accumulated builder state.</returns>
	public IRestRequestStreamPaged<TResult> Build() { Validate(); return new RestRequestStreamPagedDefinition<TResult>(State); }
}
