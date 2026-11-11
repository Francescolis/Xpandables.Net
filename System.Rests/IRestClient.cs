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
/// Defines a contract for RESTful client operations. It serves as a blueprint for implementing REST client
/// functionalities.
/// </summary>
/// <remarks>
/// The <see cref="HttpClient"/> is typically managed by the dependency injection container via 
/// <see cref="IHttpClientFactory"/> and should not be disposed by the consumer.
/// </remarks>
public interface IRestClient
{
	/// <summary>
	/// Provides an instance of HttpClient for making HTTP requests.
	/// It is typically used for sending and receiving data over the network.
	/// </summary>
	HttpClient HttpClient { get; }

	/// <summary>
	/// Sends a REST request asynchronously and returns the response.
	/// <para>The request carries its values through the part interfaces (<see cref="IRestBasicAuthentication"/>,
	/// <see cref="IRestByteArray"/>, <see cref="IRestCookie"/>, <see cref="IRestFormUrlEncoded"/>, <see cref="IRestHeader"/>,
	/// <see cref="IRestMultipart"/>, <see cref="IRestPatch"/>, <see cref="IRestPathString"/>, <see cref="IRestQueryString"/>,
	/// <see cref="IRestStream"/>, <see cref="IRestString"/>), or none for a request without parameters or body.</para>
	/// </summary>
	/// <typeparam name="TRestRequest">This type parameter represents the type of the request to be sent.</typeparam>
	/// <param name="request">The request to be sent.</param>
	/// <param name="cancellationToken">A cancellation token to observe while waiting for the task to complete.</param>
	/// <returns>A task representing the asynchronous operation, with a response as the result.</returns>
	/// <remarks>
	/// Dispose the response (<see langword="using" />). The request implements <see cref="IRestAttributeBuilder"/>: declared
	/// <see langword="partial"/> with one of the <see cref="RestAttribute" /> derived attributes, the RestRequestGenerator
	/// implements it (XRR005 reports a request that is not partial); or it implements the interface itself.
	/// </remarks>
	/// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
	/// <exception cref="RestConfigurationException">The request or the application is misconfigured (no JSON metadata, a
	/// location that disagrees with the request, no composer for its values, no response composer for the response, no
	/// stream deserializer, no <see cref="IRestAttributeBuilder"/>).</exception>
	/// <exception cref="ArgumentException">A path value is null, empty, "." or "..", or the attribute builder, a
	/// composer or an interceptor raised one while the request was composed. Nothing is sent.</exception>
	/// <exception cref="InvalidOperationException">The composed path still holds a <c>{placeholder}</c>, or the
	/// attribute builder, a composer or an interceptor failed while the request was composed. Nothing is
	/// sent.</exception>
	Task<RestResponse> SendAsync<TRestRequest>(TRestRequest request, CancellationToken cancellationToken = default)
		where TRestRequest : IRestRequest;
}
