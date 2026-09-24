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
/// not to the definition. They used to be written into fields of the definition by
/// <see cref="IRestAttributeBuilder.Build(IServiceProvider)"/> and read back by the composers after
/// the interceptors had awaited, so two concurrent sends of a shared definition read each other's
/// values: one user's bearer token went out on another user's request.
/// </para>
/// <para>
/// <see cref="RestClient"/> calls <see cref="Resolve(IServiceProvider?)"/> once per send. It returns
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
	private readonly IDictionary<string, string> _pathParameters;
	private readonly IDictionary<string, string?>? _queryParameters;
	private readonly IDictionary<string, object?> _cookies;

	internal RestRequestDefinition(RestBuilderState state)
		: this(state.Snapshot(), resolved: null)
	{
	}

	/// <summary>
	/// Shares <paramref name="state"/>, which must already be a private snapshot.
	/// </summary>
	private protected RestRequestDefinition(RestBuilderState state, ResolvedValues? resolved)
	{
		_state = state;
		_resolved = resolved;

		// Read-only views: the composers only read these, and a shared definition must not be
		// writable through what it hands out.
		_pathParameters = state.PathParameters is null
			? ReadOnlyDictionary<string, string>.Empty
			: new ReadOnlyDictionary<string, string>(state.PathParameters);
		_queryParameters = state.QueryParameters is null
			? null
			: new ReadOnlyDictionary<string, string?>(state.QueryParameters);
		_cookies = state.Cookies is null
			? ReadOnlyDictionary<string, object?>.Empty
			: new ReadOnlyDictionary<string, object?>(state.Cookies);
	}

	/// <summary>
	/// The values computed for one send.
	/// </summary>
	private protected sealed record ResolvedValues(string Path, AuthenticationHeaderValue? Authentication, ElementCollection? Headers);

	/// <summary>
	/// Returns the snapshot of this definition for one send, with the path, authentication header
	/// and headers computed from <paramref name="serviceProvider"/>. Each factory runs exactly once.
	/// </summary>
	/// <param name="serviceProvider">The services of the caller. May be <see langword="null"/> only
	/// when the definition has no factory.</param>
	/// <exception cref="InvalidOperationException">A factory is configured and no service provider
	/// is available.</exception>
	internal RestRequestDefinition Resolve(IServiceProvider? serviceProvider) =>
		_resolved is not null ? this : CreateResolved(_state, ComputeValues(serviceProvider));

	/// <summary>
	/// Creates the per-send snapshot. Overridden by each derived definition so that the snapshot keeps
	/// the result interface (<see cref="IRestRequestResult{TResult}"/>, stream, paged stream) the
	/// client dispatches on.
	/// </summary>
	private protected virtual RestRequestDefinition CreateResolved(RestBuilderState state, ResolvedValues resolved) =>
		new(state, resolved);

	private ResolvedValues ComputeValues(IServiceProvider? serviceProvider)
	{
		if (serviceProvider is null
			&& (_state.PathFactory is not null || _state.AuthenticationFactory is not null || _state.HeadersFactory is not null))
		{
			throw new InvalidOperationException(
				"This request was built with a path, authentication or headers factory, which needs the caller's " +
				"services, but no IServiceProvider is available. Register the client with AddXRestClient so that " +
				"it receives one.");
		}

		return new ResolvedValues(
			_state.Path ?? _state.PathFactory?.Invoke(serviceProvider!) ?? "/",
			_state.AuthenticationHeader ?? _state.AuthenticationFactory?.Invoke(serviceProvider!),
			_state.Headers ?? _state.HeadersFactory?.Invoke(serviceProvider!));
	}

	RestAttribute IRestAttributeBuilder.Build(IServiceProvider serviceProvider)
	{
		// A snapshot answers with the values computed for its send. An unresolved definition — called
		// directly rather than through RestClient — computes them for this call only and keeps nothing.
		ResolvedValues values = _resolved ?? ComputeValues(serviceProvider);

		return new RestAttribute
		{
			Method = _state.Method!.Value,
			Path = values.Path,
			IsSecured = _state.IsSecured,
			Scheme = _state.Scheme,
			ContentType = _state.ContentType,
			Accept = _state.Accept,
			DataFormat = _state.DataFormat,
			BodyFormat = _state.BodyFormat,
			Location = ComputeLocation(values)
		};
	}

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

	// A copy: ElementCollection is a struct over shared storage, and the definition's headers must
	// not be writable by whoever receives them.
	ElementCollection IRestHeader.GetHeaders() =>
		(_resolved?.Headers ?? _state.Headers)?.Copy() ?? new ElementCollection();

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

	private RestRequestResultDefinition(RestBuilderState state, ResolvedValues resolved) : base(state, resolved) { }

	private protected override RestRequestDefinition CreateResolved(RestBuilderState state, ResolvedValues resolved) =>
		new RestRequestResultDefinition<TResult>(state, resolved);
}

internal sealed class RestRequestStreamDefinition<TResult> : RestRequestDefinition, IRestRequestStream<TResult>
	where TResult : notnull
{
	internal RestRequestStreamDefinition(RestBuilderState state) : base(state) { }

	private RestRequestStreamDefinition(RestBuilderState state, ResolvedValues resolved) : base(state, resolved) { }

	private protected override RestRequestDefinition CreateResolved(RestBuilderState state, ResolvedValues resolved) =>
		new RestRequestStreamDefinition<TResult>(state, resolved);
}

internal sealed class RestRequestStreamPagedDefinition<TResult> : RestRequestDefinition, IRestRequestStreamPaged<TResult>
	where TResult : notnull
{
	internal RestRequestStreamPagedDefinition(RestBuilderState state) : base(state) { }

	private RestRequestStreamPagedDefinition(RestBuilderState state, ResolvedValues resolved) : base(state, resolved) { }

	private protected override RestRequestDefinition CreateResolved(RestBuilderState state, ResolvedValues resolved) =>
		new RestRequestStreamPagedDefinition<TResult>(state, resolved);

	Type IRestRequestStreamPaged.ResultType => typeof(TResult);
}
