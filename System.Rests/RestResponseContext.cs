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
/// Represents the context for composing a REST response: the request, the HTTP response message and the caller's
/// services.
/// </summary>
public sealed class RestResponseContext
{
	/// <summary>
	/// Represents a required REST request object. It is initialized at the time of object creation.
	/// </summary>
	public required IRestRequest Request { get; init; }

	/// <summary>
	/// Represents an HTTP response message. It is a required property that must be initialized.
	/// </summary>
	public required HttpResponseMessage Message { get; init; }

	/// <summary>
	/// Gets the services of the caller: the scope that resolved the client, which <see cref="RestClient"/> sets.
	/// </summary>
	/// <remarks><see cref="RestResponseFactory"/> resolves composers and interceptors from these services for each
	/// response (and requires them), so that a component registered as scoped or transient sees the caller's scope rather
	/// than the root and is never shared between callers. A composer called directly needs none.</remarks>
	public IServiceProvider? Services { get; init; }

	private bool? _hasNoContent;

	/// <summary>Whether the response has no body, read once for every composer asked.</summary>
	internal bool HasNoContent => _hasNoContent ??= ResponseBuilders.RestResponses.HasNoContent(Message);
}
