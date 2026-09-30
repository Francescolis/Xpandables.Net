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
/// Represents the context for an HTTP response, including the response message and JSON serializer options.
/// </summary>
public class RestResponseContext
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
	/// Gets a value indicating whether the operation was aborted before completion.
	/// </summary>
	/// <remarks>Use this property to determine if the operation did not complete as intended due to an abort
	/// request. This can be useful for handling cleanup or alternative logic when an operation is
	/// interrupted.</remarks>
	public required bool IsAborted { get; init; }

	/// <summary>
	/// Gets the services of the caller — the scope that resolved the client — or <see langword="null"/>
	/// when the client was constructed without them.
	/// </summary>
	/// <remarks>Composers, interceptors and deserializers are resolved from these services for each
	/// response, so that a component registered as scoped or transient sees the caller's scope rather
	/// than the root and is never shared between callers.</remarks>
	public IServiceProvider? Services { get; init; }
}
