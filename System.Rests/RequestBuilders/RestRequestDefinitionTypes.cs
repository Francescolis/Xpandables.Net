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
using System.Collections.ObjectModel;
using System.Net.Http.Headers;

using static System.Rests.RestSettings;

namespace System.Rests.RequestBuilders;

/// <summary>
/// A request produced by <see cref="RestRequestBuilder"/>. Immutable: it can be kept in a static field
/// and sent concurrently.
/// </summary>
/// <remarks>
/// <para>
/// The path, authentication header and headers may come from factories that read the caller's
/// services (the signed-in user's token, a per-tenant base path). Those values belong to one send,
/// not to the definition: writing them into fields of a shared definition, read back by the composers
/// after the interceptors have awaited, would let two concurrent sends read each other's values and
/// send one user's bearer token on another user's request.
/// </para>
/// <para>
/// <see cref="RestClient"/> calls <see cref="Resolve(IServiceProvider)"/> once per send. It returns
/// a snapshot of the same concrete type carrying the values computed for that send; the definition
/// itself never changes after construction.
/// </para>
/// </remarks>
internal class RestRequestDefinition :
	IRestRequest, IRestAttributeBuilder,
	IRestPathString, IRestQueryString, IRestHeader, IRestString, IRestBasicAuthentication, IRestCookie
{
	private readonly RestBuilderState _state;
	private readonly ResolvedValues? _resolved;
	private readonly RestAttribute? _attribute;
	private readonly IDictionary<string, string> _pathParameters;
	private readonly IDictionary<string, string?>? _queryParameters;
	private readonly IDictionary<string, object?> _cookies;

	internal RestRequestDefinition(RestBuilderState state)
	{
		_state = state.Snapshot();

		// Read-only views: the composers only read these, and a shared definition must not be writable through what
		// it hands out.
		_pathParameters = _state.PathParameters is null
			? ReadOnlyDictionary<string, string>.Empty
			: new ReadOnlyDictionary<string, string>(_state.PathParameters);
		_queryParameters = _state.QueryParameters is null
			? null
			: new ReadOnlyDictionary<string, string?>(_state.QueryParameters);
		_cookies = _state.Cookies is null
			? ReadOnlyDictionary<string, object?>.Empty
			: new ReadOnlyDictionary<string, object?>(_state.Cookies);

		// Without factories nothing depends on the send: the values and the attribute are computed once, and Resolve
		// returns this definition, so no snapshot is built per send.
		if (_state.PathFactory is null && _state.AuthenticationFactory is null && _state.HeadersFactory is null)
		{
			_resolved = new ResolvedValues(_state.Path ?? "/", _state.AuthenticationHeader, Freeze(_state.Headers));
			_attribute = BuildAttribute(_resolved);
		}
	}

	/// <summary>
	/// The snapshot of <paramref name="source"/> for one send: it shares the source state and read-only views and
	/// carries the values its factories computed.
	/// </summary>
	private protected RestRequestDefinition(RestRequestDefinition source, ResolvedValues resolved)
	{
		_state = source._state;
		_pathParameters = source._pathParameters;
		_queryParameters = source._queryParameters;
		_cookies = source._cookies;
		_resolved = resolved;
		_attribute = BuildAttribute(resolved);
		IsPerSend = true;
	}

	/// <summary>Whether this is the snapshot of one send, whose attribute is built for that send only.</summary>
	internal bool IsPerSend { get; }

	/// <summary>The plan of the fixed attribute, kept by <see cref="RestRequestFactory"/> (written once, by any send).
	/// </summary>
	internal RestRequestPlan? Plan { get; set; }

	/// <summary>
	/// The values computed for one send.
	/// </summary>
	private protected sealed record ResolvedValues(string Path, AuthenticationHeaderValue? Authentication, IReadOnlyCollection<ElementEntry>? Headers);

	/// <summary>
	/// Returns the snapshot of this definition for one send, with the path, authentication header
	/// and headers computed from <paramref name="serviceProvider"/>. Each factory runs exactly once. A definition
	/// without factories, or a snapshot, is its own.
	/// </summary>
	/// <param name="serviceProvider">The services of the caller.</param>
	internal RestRequestDefinition Resolve(IServiceProvider serviceProvider) =>
		_resolved is not null ? this : CreateResolved(ComputeValues(serviceProvider));

	/// <summary>
	/// Creates the per-send snapshot. Overridden by each derived definition so that the snapshot keeps
	/// the result interface (<see cref="IRestRequestResult{TResult}"/>, stream, paged stream) the
	/// client dispatches on.
	/// </summary>
	private protected virtual RestRequestDefinition CreateResolved(ResolvedValues resolved) => new(this, resolved);

	private ResolvedValues ComputeValues(IServiceProvider serviceProvider) =>
		new(
			_state.Path ?? _state.PathFactory?.Invoke(serviceProvider) ?? "/",
			_state.AuthenticationHeader ?? _state.AuthenticationFactory?.Invoke(serviceProvider),
			Freeze(_state.Headers ?? _state.HeadersFactory?.Invoke(serviceProvider)));

	/// <summary>A read-only copy: nothing handed out can change the definition.</summary>
	private static ReadOnlyCollection<ElementEntry>? Freeze(ElementCollection? headers) =>
		headers is null ? null : new ReadOnlyCollection<ElementEntry>([.. headers]);

	// A definition called directly rather than through RestClient computes its values for this call only and keeps
	// nothing.
	RestAttribute IRestAttributeBuilder.Build(IServiceProvider serviceProvider) =>
		_attribute ?? BuildAttribute(ComputeValues(serviceProvider));

	private RestAttribute BuildAttribute(ResolvedValues values) => new()
	{
		Method = _state.Method!.Value,
		Path = values.Path,
		IsSecured = _state.IsSecured,
		Scheme = _state.Scheme,
		ContentType = _state.ContentType,
		Accept = _state.Accept,
		BodyFormat = BodyFormat.String,
		Location = ComputeLocation(values)
	};

	private Location ComputeLocation(ResolvedValues values)
	{
		Location location = _state.Method switch
		{
			Method.GET or Method.DELETE or Method.HEAD or Method.OPTIONS or Method.TRACE => Location.Query,
			_ => default
		};

		if (_state.Body is not null)
		{
			location |= Location.Body;
		}

		if (_state.PathParameters is { Count: > 0 })
		{
			location |= Location.Path;
		}

		if (_state.QueryParameters is { Count: > 0 })
		{
			location |= Location.Query;
		}

		if (values.Headers is not null)
		{
			location |= Location.Header;
		}

		if (values.Authentication is not null)
		{
			location |= Location.BasicAuth;
		}

		if (_state.Cookies is { Count: > 0 })
		{
			location |= Location.Cookie;
		}

		return location == default ? Location.Query : location;
	}

	IDictionary<string, string> IRestPathString.GetPathString() => _pathParameters;

	IDictionary<string, string?>? IRestQueryString.GetQueryString() => _queryParameters;

	IReadOnlyCollection<ElementEntry> IRestHeader.GetHeaders() =>
		_resolved?.Headers ?? Freeze(_state.Headers) ?? (IReadOnlyCollection<ElementEntry>)[];

	string? IRestHeader.GetHeaderModelName() =>
		_state.HeaderModelName;

	object IRestString.GetStringContent() =>
		_state.Body ?? this;

	AuthenticationHeaderValue IRestBasicAuthentication.GetAuthenticationHeaderValue() =>
		_resolved?.Authentication ?? _state.AuthenticationHeader!;

	IDictionary<string, object?> IRestCookie.GetCookieHeaderValue() => _cookies;
}

internal sealed class RestRequestResultDefinition<TResult> : RestRequestDefinition, IRestRequestResult<TResult>
	where TResult : notnull
{
	internal RestRequestResultDefinition(RestBuilderState state) : base(state) { }

	private RestRequestResultDefinition(RestRequestDefinition source, ResolvedValues resolved) : base(source, resolved) { }

	private protected override RestRequestDefinition CreateResolved(ResolvedValues resolved) =>
		new RestRequestResultDefinition<TResult>(this, resolved);
}

internal sealed class RestRequestStreamDefinition<TResult> : RestRequestDefinition, IRestRequestStream<TResult>, IRestStreamDeserializer<TResult>
	where TResult : notnull
{
	internal RestRequestStreamDefinition(RestBuilderState state) : base(state) { }

	private RestRequestStreamDefinition(RestRequestDefinition source, ResolvedValues resolved) : base(source, resolved) { }

	private protected override RestRequestDefinition CreateResolved(ResolvedValues resolved) =>
		new RestRequestStreamDefinition<TResult>(this, resolved);
}

internal sealed class RestRequestStreamPagedDefinition<TResult> : RestRequestDefinition, IRestRequestStreamPaged<TResult>, IRestStreamPagedDeserializer<TResult>
	where TResult : notnull
{
	internal RestRequestStreamPagedDefinition(RestBuilderState state) : base(state) { }

	private RestRequestStreamPagedDefinition(RestRequestDefinition source, ResolvedValues resolved) : base(source, resolved) { }

	private protected override RestRequestDefinition CreateResolved(ResolvedValues resolved) =>
		new RestRequestStreamPagedDefinition<TResult>(this, resolved);
}
