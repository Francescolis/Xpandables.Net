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
namespace System.Rests;

/// <summary>
/// The HTTP request message composed for a REST request, ready to be sent.
/// </summary>
/// <remarks>Owns the message: disposing this instance disposes the message and its content.</remarks>
public sealed class RestRequest : IDisposable
{
    /// <summary>
    /// Gets the HTTP request message associated with this operation.
    /// </summary>
    /// <remarks>Use this property to access or inspect the underlying HTTP request, including its headers,
    /// method, URI, and content. The property is required and must be initialized before use.</remarks>
    public required HttpRequestMessage HttpRequestMessage { get; init; }

    /// <summary>
    /// Gets the response a request interceptor returned instead of sending the request; <see langword="null"/> when the
    /// request is to be sent.
    /// </summary>
    /// <remarks>The caller owns it, as any response. Disposing this request disposes the message only.</remarks>
    public RestResponse? Response { get; init; }

    /// <inheritdoc/>
    public void Dispose() => HttpRequestMessage.Dispose();
}
