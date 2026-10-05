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
/// Encapsulates the context for building a REST request: its attribute, the request, the HTTP request message being
/// built, the abort flag and the caller's services.
/// </summary>
public sealed class RestRequestContext
{
	/// <summary>
	/// Represents a required attribute of type RestAttribute. 
	/// It is initialized at the time of object creation.
	/// </summary>
	public required RestAttribute Attribute { get; init; }

	/// <summary>
	/// Represents the required REST request being composed.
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
	/// <remarks>A request interceptor sets it to <see langword="true"/> to stop the pipeline: no later interceptor and no
	/// composer runs, nothing is sent, and <see cref="RestClient"/> returns a failure with status 499 and an
	/// <see cref="OperationCanceledException"/>.</remarks>
	public required bool IsAborted { get; set; }

	/// <summary>
	/// Gets the services of the caller: the scope that resolved the client, which <see cref="RestClient"/> sets.
	/// </summary>
	/// <remarks><see cref="RestRequestFactory"/> resolves composers and interceptors from these services for each request
	/// (and requires them), so that a component registered as scoped or transient sees the caller's scope rather than the
	/// root and is never shared between callers. A composer called directly needs none.</remarks>
	public IServiceProvider? Services { get; init; }

	/// <summary>What the attribute fixes, set by <see cref="RestRequestFactory"/>; composers called outside of it read
	/// the attribute.</summary>
	internal RestRequestPlan? Plan { get; set; }
}
