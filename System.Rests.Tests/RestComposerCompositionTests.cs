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
using System.Rests.RequestBuilders;

namespace System.Rests.Tests;

/// <summary>
/// Covers what the request composers actually put on the wire.
/// </summary>
public sealed class RestComposerCompositionTests
{
    private static RestRequestContext Context(IRestRequest request, string path, RestSettings.Location location)
    {
        var attribute = new RestGetAttribute(path) { Location = location };

        return new RestRequestContext
        {
            Attribute = attribute,
            Request = request,
            // The factory seeds RequestUri from the attribute path before running any composer.
            Message = new HttpRequestMessage { RequestUri = new Uri(path, UriKind.RelativeOrAbsolute) },
            IsAborted = false
        };
    }

    [Fact]
    public async Task PathThenQuery_QueryComposerKeepsTheSubstitutedPath()
    {
        var request = new PathAndQueryRequest();
        RestRequestContext context = Context(
            request,
            "/users/{id}/posts",
            RestSettings.Location.Path | RestSettings.Location.Query);

        // Composers run in Order: path (10) then query (20).
        await new RestPathStringComposer().ComposeAsync(context);
        await new RestQueryStringComposer().ComposeAsync(context);

        string uri = context.Message.RequestUri!.OriginalString;

        // The query composer used to rebuild from the attribute template, discarding the
        // substitution and sending "{id}" literally.
        Assert.StartsWith("/users/42/posts", uri, StringComparison.Ordinal);
        Assert.DoesNotContain("{id}", uri, StringComparison.Ordinal);
        Assert.Contains("page=1", uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PathParameters_AreUrlEscaped()
    {
        var request = new EscapingPathRequest();
        RestRequestContext context = Context(request, "/files/{name}", RestSettings.Location.Path);

        await new RestPathStringComposer().ComposeAsync(context);

        string uri = context.Message.RequestUri!.OriginalString;

        // A raw '/' would turn one segment into two and rewrite the route.
        Assert.Equal("/files/a%2Fb%3Fc%23d", uri);
    }

    [Fact]
    public async Task QueryParameters_NullValueIsOmitted()
    {
        var request = new NullableQueryRequest();
        RestRequestContext context = Context(request, "/search", RestSettings.Location.Query);

        await new RestQueryStringComposer().ComposeAsync(context);

        string uri = context.Message.RequestUri!.OriginalString;

        Assert.Contains("q=term", uri, StringComparison.Ordinal);
        Assert.DoesNotContain("skip", uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cookies_AreEmittedAsACookieHeader()
    {
        var request = new CookieRequest();
        RestRequestContext context = Context(request, "/session", RestSettings.Location.Cookie);

        await new RestCookieComposer().ComposeAsync(context);

        // Cookies used to be written into HttpRequestMessage.Options, a client-local property bag
        // that never reaches the wire, so IRestCookie was a silent no-op.
        Assert.True(context.Message.Headers.TryGetValues("Cookie", out IEnumerable<string>? values));

        string cookie = string.Join(string.Empty, values!);

        Assert.Contains("sid=abc123", cookie, StringComparison.Ordinal);
        Assert.Contains("theme=dark", cookie, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cookies_EmptySource_AddsNoHeader()
    {
        var request = new EmptyCookieRequest();
        RestRequestContext context = Context(request, "/session", RestSettings.Location.Cookie);

        await new RestCookieComposer().ComposeAsync(context);

        Assert.False(context.Message.Headers.Contains("Cookie"));
    }

    [Fact]
    public async Task HeaderModel_EmitsKeyAndValueIntact()
    {
        var request = new ModelHeaderRequest();
        RestRequestContext context = Context(request, "/resource", RestSettings.Location.Header);

        await new RestHeaderComposer().ComposeAsync(context);

        Assert.True(context.Message.Headers.TryGetValues("X-Model", out IEnumerable<string>? values));

        string header = string.Join(string.Empty, values!);

        // Pins the format against the redundant nested string.Join that used to build it. That code
        // was not, as first reported, splitting values into characters: for a single string argument
        // overload resolution picks params string[] over IEnumerable<char>, returning it unchanged.
        Assert.Equal("Authorization,token", header);
    }

    [Fact] // like every other header, the model header replaces a value set earlier under its name
    public async Task HeaderModel_ReplacesAnExistingValue()
    {
        var request = new ModelHeaderRequest();
        RestRequestContext context = Context(request, "/resource", RestSettings.Location.Header);
        context.Message.Headers.TryAddWithoutValidation("X-Model", "stale");

        await new RestHeaderComposer().ComposeAsync(context);

        Assert.Equal(["Authorization,token"], context.Message.Headers.GetValues("X-Model"));
    }

    [Fact] // a model name of the body's scope is refused by the request's headers without throwing, as before
    public async Task HeaderModel_WithAContentScopedName_DoesNotThrow()
    {
        var request = new ContentScopedModelHeaderRequest();
        RestRequestContext context = Context(request, "/resource", RestSettings.Location.Header);

        await new RestHeaderComposer().ComposeAsync(context);

        Assert.False(context.Message.Headers.NonValidated.Contains("Content-Language"));
    }

    private sealed class ContentScopedModelHeaderRequest : IRestHeader
    {
        public IReadOnlyCollection<ElementEntry> GetHeaders() => new ElementCollection { { "a", "1" } };

        public string? GetHeaderModelName() => "Content-Language";
    }

    [Fact]
    public async Task Headers_MultipleValues_AreAllEmitted()
    {
        var request = new MultiValueHeaderRequest();
        RestRequestContext context = Context(request, "/resource", RestSettings.Location.Header);

        await new RestHeaderComposer().ComposeAsync(context);

        Assert.True(context.Message.Headers.TryGetValues("X-Multi", out IEnumerable<string>? values));
        Assert.Equal(["one", "two"], values!.ToArray());
    }

    private sealed class PathAndQueryRequest : IRestPathString, IRestQueryString
    {
        public IDictionary<string, string> GetPathString() =>
            new Dictionary<string, string> { ["id"] = "42" };

        public IDictionary<string, string?>? GetQueryString() =>
            new Dictionary<string, string?> { ["page"] = "1" };
    }

    private sealed class EscapingPathRequest : IRestPathString
    {
        public IDictionary<string, string> GetPathString() =>
            new Dictionary<string, string> { ["name"] = "a/b?c#d" };
    }

    private sealed class NullableQueryRequest : IRestQueryString
    {
        public IDictionary<string, string?>? GetQueryString() =>
            new Dictionary<string, string?> { ["q"] = "term", ["skip"] = null };
    }

    private sealed class CookieRequest : IRestCookie
    {
        public IDictionary<string, object?> GetCookieHeaderValue() =>
            new Dictionary<string, object?> { ["sid"] = "abc123", ["theme"] = "dark" };
    }

    private sealed class EmptyCookieRequest : IRestCookie
    {
        public IDictionary<string, object?> GetCookieHeaderValue() =>
            new Dictionary<string, object?>();
    }

    private sealed class ModelHeaderRequest : IRestHeader
    {
        public IReadOnlyCollection<ElementEntry> GetHeaders()
        {
            var collection = new ElementCollection();
            collection.Add("Authorization", ["token"]);
            return collection;
        }

        public string? GetHeaderModelName() => "X-Model";
    }

    private sealed class MultiValueHeaderRequest : IRestHeader
    {
        public IReadOnlyCollection<ElementEntry> GetHeaders()
        {
            var collection = new ElementCollection();
            collection.Add("X-Multi", ["one", "two"]);
            return collection;
        }
    }
}
