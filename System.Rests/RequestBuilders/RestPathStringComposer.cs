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
/// Composes a request URI by adding path string parameters from the request context. It modifies the base path with
/// provided parameters.
/// </summary>
public sealed class RestPathStringComposer : IRestRequestComposer
{
    /// <inheritdoc/>
    public int Order => 10;

    /// <inheritdoc/>
    public bool CanCompose(RestRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Request is IRestPathString
            && context.Attribute.Location.Includes(Location.Path);
    }

    /// <inheritdoc/>
    public ValueTask ComposeAsync(RestRequestContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        RestComposition.EnsureCanCompose(this, context);

        IDictionary<string, string> pathString = ((IRestPathString)context.Request).GetPathString();

        if (pathString.Count > 0)
        {
            // The running URI, not the attribute template. The factory seeds RequestUri from
            // Attribute.Path, and reading the template instead would discard anything an
            // earlier composer had already applied.
            string basePath = RestComposition.RunningPath(context);

            string path = RestUriExtensions.AddPathString(basePath, pathString, context.Request.GetType().Name);

            context.Message.RequestUri = new Uri(path, UriKind.RelativeOrAbsolute);
        }
        return ValueTask.CompletedTask;
    }
}
