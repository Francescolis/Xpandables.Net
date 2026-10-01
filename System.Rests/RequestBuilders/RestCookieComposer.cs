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
using System.Globalization;
using System.Text;

using static System.Rests.RestSettings;

namespace System.Rests.RequestBuilders;

/// <summary>
/// Composes cookies from the request context if the location is set to Cookie.
/// It emits them as a single <c>Cookie</c> request header. Values are percent-encoded: a ';' or '=' in a value would
/// otherwise start another cookie.
/// </summary>
public sealed class RestCookieComposer : IRestRequestComposer
{
    /// <inheritdoc/>
    public int Order => 40;

    /// <inheritdoc/>
    public bool CanCompose(RestRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Request is IRestCookie
            && (context.Attribute.Location & Location.Cookie) == Location.Cookie;
    }

    /// <inheritdoc/>
    public ValueTask ComposeAsync(RestRequestContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        RestComposition.EnsureCanCompose(this, context);

        IDictionary<string, object?> cookieSource
             = ((IRestCookie)context.Request).GetCookieHeaderValue();

        if (cookieSource.Count == 0)
        {
            return ValueTask.CompletedTask;
        }

        // Cookies used to be written into HttpRequestMessage.Options, which is a per-request
        // property bag local to the client — nothing ever transferred it onto the wire, so
        // IRestCookie was silently a no-op. They belong in a Cookie header, as name=value pairs
        // separated by "; " per RFC 6265 section 4.2.1.
        StringBuilder builder = new();

        foreach (KeyValuePair<string, object?> parameter in cookieSource)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(parameter.Key))
            {
                continue;
            }

            if (builder.Length > 0)
            {
                _ = builder.Append("; ");
            }

            _ = builder.Append(parameter.Key)
                .Append('=')
                .Append(Uri.EscapeDataString(Convert.ToString(parameter.Value, CultureInfo.InvariantCulture) ?? string.Empty));
        }

        if (builder.Length > 0)
        {
            // TryAddWithoutValidation: cookie values legitimately contain characters that the
            // strict header parser rejects, and a rejected cookie must not fail the request.
            _ = context.Message.Headers.TryAddWithoutValidation("Cookie", builder.ToString());
        }

        return ValueTask.CompletedTask;
    }
}
