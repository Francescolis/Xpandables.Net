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
/// built and the caller's services.
/// </summary>
public sealed class RestRequestContext
{
	/// <summary>The REST attribute of the request.</summary>
	public required RestAttribute Attribute { get; init; }

	/// <summary>The REST request being composed.</summary>
	public required IRestRequest Request { get; init; }

	/// <summary>The HTTP request message being built.</summary>
	/// <remarks>Composers and request interceptors write into this message; it is never replaced. It carries what the
	/// client set on it (version, authorization flag, idempotency key, replay flag of its body).</remarks>
	public required HttpRequestMessage Message { get; init; }

	/// <summary>
	/// Gets the options of the client that sends the request, which <see cref="RestClient"/> sets;
	/// <see langword="null"/> for a context built by hand, which <see cref="RestRequestFactory"/> reads as no option
	/// set.
	/// </summary>
	public RestClientOptions? Options { get; init; }

	/// <summary>
	/// Gets the services of the caller: the scope that resolved the client, which <see cref="RestClient"/> sets.
	/// </summary>
	/// <remarks><see cref="RestRequestFactory"/> resolves composers and interceptors from these services for each request
	/// (and requires them), so that a component registered as scoped or transient sees the caller's scope rather than the
	/// root and is never shared between callers. A composer called directly needs none.</remarks>
	public IServiceProvider? Services { get; init; }
}
