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
using System.Diagnostics.CodeAnalysis;

using static System.Rests.RestSettings;

namespace System.Rests.RequestBuilders;

/// <summary>
/// Composes the body of an <see cref="IRestStream"/> request (<see cref="BodyFormat.Stream"/>) from its stream, and
/// records whether it can be sent again.
/// </summary>
public sealed class RestStreamComposer : IRestRequestComposer
{
    /// <inheritdoc/>
    public int Order => 100;

    /// <inheritdoc/>
    public bool CanCompose(RestRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Request is IRestStream
            && context.Attribute.Location.Includes(Location.Body)
            && context.Attribute.BodyFormat == BodyFormat.Stream;
    }

    /// <inheritdoc/>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "Ownership of the content passes to the HttpRequestMessage, which disposes it with the message.")]
    public ValueTask ComposeAsync(RestRequestContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        RestComposition.EnsureCanCompose(this, context);

        Stream stream = ((IRestStream)context.Request).GetStream();
        var streamContent = new StreamContent(stream);
        if (stream.CanSeek)
        {
            context.Message.Options.Set(RestMessageOptions.SeekableBody, streamContent);
        }

        RestComposition.SetBody(context, streamContent);
        return ValueTask.CompletedTask;
    }
}
