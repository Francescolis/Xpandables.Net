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

        RestComposition.EnsureCanCompose(this, context);

        IDictionary<string, string?>? queryString = ((IRestQueryString)context.Request).GetQueryString();
        if (queryString is not { Count: > 0 })
        {
            // Nothing to append (a built GET without parameters): the URI stays as it is.
            return ValueTask.CompletedTask;
        }

        // The running URI, not the attribute template: it keeps the substitution performed by
        // RestPathStringComposer, which runs earlier, so a request implementing both
        // IRestPathString and IRestQueryString sends its placeholders filled in.
        string basePath = RestComposition.RunningPath(context);

        string queryStringPath = basePath.AddQueryString(queryString);

        context.Message.RequestUri = new Uri(queryStringPath, UriKind.RelativeOrAbsolute);
        return ValueTask.CompletedTask;
    }
}
