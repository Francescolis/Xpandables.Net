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
/// Encapsulates the context for a REST request, including attributes, request details, response message, and
/// serialization options.
/// </summary>
public sealed class RestRequestContext
{
	/// <summary>
	/// Represents a required attribute of type RestAttribute. 
	/// It is initialized at the time of object creation.
	/// </summary>
	public required RestAttribute Attribute { get; init; }

	/// <summary>
	/// Represents a required HTTP request of type TRestRequest. 
	/// It is initialized at the time of object creation.
	/// </summary>
	public required IRestRequest Request { get; init; }

	/// <summary>
	/// Represents an HTTP request message. It is a required property that must be initialized.
	/// </summary>
	public required HttpRequestMessage Message { get; set; }

	/// <summary>
	/// Gets or sets a value indicating whether the operation has been aborted.
	/// </summary>
	/// <remarks>If set to <see langword="true"/>, the operation was terminated before completion. This
	/// property can be used to check the current state of the operation and may affect subsequent processing or state
	/// management.</remarks>
	public required bool IsAborted { get; set; }

	/// <summary>
	/// Gets the services of the caller: the scope that resolved the client, which <see cref="RestClient"/> sets.
	/// </summary>
	/// <remarks><see cref="RestRequestFactory"/> resolves composers and interceptors from these services for each request
	/// (and requires them), so that a component registered as scoped or transient sees the caller's scope rather than the
	/// root and is never shared between callers. A composer called directly needs none.</remarks>
	public IServiceProvider? Services { get; init; }
}
