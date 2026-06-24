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

namespace System.Rests;

using static RestSettings;

internal class RestRequestDefinition :
    IRestRequest, IRestAttributeBuilder,
    IRestPathString, IRestQueryString, IRestHeader, IRestString, IRestBasicAuthentication, IRestCookie
{
    private readonly RestBuilderState _state;
    private AuthenticationHeaderValue? _resolvedAuth;
    private ElementCollection? _resolvedHeaders;
    private string? _resolvedPath;

    internal RestRequestDefinition(RestBuilderState state) => _state = state;

    RestAttribute IRestAttributeBuilder.Build(IServiceProvider serviceProvider)
    {
        _resolvedPath = _state.Path ?? _state.PathFactory?.Invoke(serviceProvider) ?? "/";
        _resolvedAuth = _state.AuthenticationHeader ?? _state.AuthenticationFactory?.Invoke(serviceProvider);
        _resolvedHeaders = _state.Headers ?? _state.HeadersFactory?.Invoke(serviceProvider);

        return new RestAttribute
        {
            Method = _state.Method!.Value,
            Path = _resolvedPath,
            IsSecured = _state.IsSecured,
            Scheme = _state.Scheme,
            ContentType = _state.ContentType,
            Accept = _state.Accept,
            DataFormat = _state.DataFormat,
            BodyFormat = _state.BodyFormat,
            Location = ComputeLocation()
        };
    }

    private Location ComputeLocation()
    {
        Location location = _state.Method switch
        {
            Method.GET or Method.DELETE or Method.HEAD or Method.OPTIONS or Method.TRACE => Location.Query,
            _ => default
        };

        if (_state.Body is not null) location |= Location.Body;
        if (_state.PathParameters is { Count: > 0 }) location |= Location.Path;
        if (_state.QueryParameters is { Count: > 0 }) location |= Location.Query;
        if (_resolvedHeaders is not null) location |= Location.Header;
        if (_resolvedAuth is not null) location |= Location.BasicAuth;
        if (_state.Cookies is { Count: > 0 }) location |= Location.Cookie;

        return location == default ? Location.Query : location;
    }

    IDictionary<string, string> IRestPathString.GetPathString() =>
        _state.PathParameters ?? new Dictionary<string, string>();

    IDictionary<string, string?>? IRestQueryString.GetQueryString() =>
        _state.QueryParameters;

    ElementCollection IRestHeader.GetHeaders() =>
        _resolvedHeaders ?? _state.Headers ?? ElementCollection.Empty;

    string? IRestHeader.GetHeaderModelName() =>
        _state.HeaderModelName;

    object IRestString.GetStringContent() =>
        _state.Body ?? this;

    AuthenticationHeaderValue IRestBasicAuthentication.GetAuthenticationHeaderValue() =>
        _resolvedAuth ?? _state.AuthenticationHeader!;

    IDictionary<string, object?> IRestCookie.GetCookieHeaderValue() =>
        _state.Cookies ?? new Dictionary<string, object?>();
}

internal sealed class RestRequestResultDefinition<TResult> : RestRequestDefinition, IRestRequestResult<TResult>
    where TResult : notnull
{
    internal RestRequestResultDefinition(RestBuilderState state) : base(state) { }
}

internal sealed class RestRequestStreamDefinition<TResult> : RestRequestDefinition, IRestRequestStream<TResult>
    where TResult : notnull
{
    internal RestRequestStreamDefinition(RestBuilderState state) : base(state) { }
}

internal sealed class RestRequestStreamPagedDefinition<TResult> : RestRequestDefinition, IRestRequestStreamPaged<TResult>
    where TResult : notnull
{
    internal RestRequestStreamPagedDefinition(RestBuilderState state) : base(state) { }

    Type IRestRequestStreamPaged.ResultType => typeof(TResult);
}
