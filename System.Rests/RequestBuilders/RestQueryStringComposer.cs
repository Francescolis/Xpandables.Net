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
using System.Text;
using System.Text.Encodings.Web;

using static System.Rests.RestSettings;

namespace System.Rests.RequestBuilders;

/// <summary>
/// Composes the query string for a REST request based on the provided context. Updates the request URI with the
/// constructed query string.
/// </summary>
public sealed class RestQueryStringComposer : IRestRequestComposer
{
    /// <inheritdoc/>
    public int Order => 20;

    /// <inheritdoc/>
    public bool CanCompose(RestRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Request is IRestQueryString
            && (context.Attribute.Location & Location.Query) == Location.Query;
    }

    /// <inheritdoc/>
    public ValueTask ComposeAsync(RestRequestContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (!CanCompose(context))
        {
            throw new InvalidOperationException("The current composer cannot compose the given request context.");
        }

        IDictionary<string, string?>? queryString = ((IRestQueryString)context.Request).GetQueryString();

        // The running URI, not the attribute template. Attribute.Path defaults to "/" and is never
        // null, so reading it first made the fallbacks dead code and discarded the substitution
        // performed by RestPathStringComposer, which runs earlier: a request implementing both
        // IRestPathString and IRestQueryString sent its placeholders literally.
        string basePath = context.Message.RequestUri?.OriginalString
            ?? context.Attribute.Path
            ?? "/";

        string queryStringPath = basePath.AddQueryString(queryString);

        context.Message.RequestUri = new Uri(queryStringPath, UriKind.RelativeOrAbsolute);
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Provides extension methods for adding query strings to URIs.
/// </summary>
public static class HttpClientRequestQueryStringExtensions
{
    /// <summary>
    /// Adds the specified query string to the given path.
    /// </summary>
    /// <param name="path">The base path to which the query string will be added.</param>
    /// <param name="queryString">The query string parameters to add.</param>
    /// <returns>The path with the query string appended.</returns>
    public static string AddQueryString(
    this string path,
    IDictionary<string, string?>? queryString)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (queryString is null)
        {
            return path;
        }

        int anchorIndex = path.IndexOf('#', StringComparison.InvariantCulture);
        string uriToBeAppended = path;
        string anchorText = "";

        if (anchorIndex != -1)
        {
            anchorText = path[anchorIndex..];
            uriToBeAppended = path[..anchorIndex];
        }

        bool hasQuery = uriToBeAppended.Contains('?', StringComparison.InvariantCulture);

        StringBuilder sb = new();
        _ = sb.Append(uriToBeAppended);
        foreach (KeyValuePair<string, string?> parameter in queryString)
        {
            // A null value omits the parameter, as the builder API documents. Emitting a bare
            // "key=" instead is a different thing on the wire: present but empty.
            if (parameter.Value is null)
            {
                continue;
            }

            _ = sb.Append(hasQuery ? '&' : '?');
            _ = sb.Append(UrlEncoder.Default.Encode(parameter.Key));
            _ = sb.Append('=');
            _ = sb.Append(UrlEncoder.Default.Encode(parameter.Value));
            hasQuery = true;
        }

        _ = sb.Append(anchorText);
        return sb.ToString();
    }
}
