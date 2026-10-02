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
using System.Text;

using static System.Rests.RestSettings;

namespace System.Rests.RequestBuilders;

/// <summary>
/// Composes HTTP request headers from a given RestRequestContext. It adds headers based on the request's model name or
/// directly from the header source.
/// </summary>
/// <remarks>Each header replaces any value already set under the same name. A content header (Content-Language,
/// Content-Disposition...) goes to the body's headers; without a body it is ignored. With a model name
/// (<see cref="IRestHeader.GetHeaderModelName"/>), the entries are added as one header of that name,
/// <c>key1,value1;key2,value2</c>.</remarks>
public sealed class RestHeaderComposer : IRestRequestComposer
{
    /// <inheritdoc/>
    /// <remarks>After the body composers (100): a content header is applied to the content, which exists by
    /// then.</remarks>
    public int Order => 110;

    /// <inheritdoc/>
    public bool CanCompose(RestRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Request is IRestHeader
            && (context.Attribute.Location & Location.Header) == Location.Header;
    }

    /// <inheritdoc/>
    public ValueTask ComposeAsync(RestRequestContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        RestComposition.EnsureCanCompose(this, context);

        IReadOnlyCollection<ElementEntry> headerSource = ((IRestHeader)context.Request).GetHeaders();

        if (((IRestHeader)context.Request).GetHeaderModelName() is string modelName)
        {
            var headerValue = new StringBuilder();
            foreach (ElementEntry entry in headerSource)
            {
                if (headerValue.Length > 0)
                {
                    _ = headerValue.Append(';');
                }

                _ = headerValue.Append(entry.Key).Append(',').Append(entry.Values.ToString());
            }

            // Remove throws for a name of the body's scope; such a name is refused by the add, without throwing.
            if (context.Message.Headers.NonValidated.Contains(modelName))
            {
                _ = context.Message.Headers.Remove(modelName);
            }

            _ = context.Message.Headers.TryAddWithoutValidation(modelName, headerValue.ToString());
        }
        else
        {
            foreach (ElementEntry parameter in headerSource)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // A content-scoped name (Content-Type, Content-Language...) is refused by the request's headers, without
                // throwing: it goes to the body's headers, when there is a body.
                if (!Replace(context.Message.Headers, parameter) && context.Message.Content is { } content)
                {
                    _ = Replace(content.Headers, parameter);
                }
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>Replaces the values of <paramref name="header"/> in <paramref name="headers"/>; false when the name does not
    /// belong there.</summary>
    /// <remarks>Remove throws for a name of the wrong scope, NonValidated.Contains does not. Values are added without
    /// boxing the <see cref="Microsoft.Extensions.Primitives.StringValues"/>.</remarks>
    private static bool Replace(HttpHeaders headers, ElementEntry header)
    {
        if (headers.NonValidated.Contains(header.Key))
        {
            _ = headers.Remove(header.Key);
        }

        return header.Values.Count == 1
            ? headers.TryAddWithoutValidation(header.Key, header.Values.ToString())
            : headers.TryAddWithoutValidation(header.Key, header.Values.ToArray());
    }
}
