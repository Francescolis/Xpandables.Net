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
/// The exception that is thrown when a REST request or response cannot be processed because of how the
/// application is configured, rather than because of the exchange with the server.
/// </summary>
/// <remarks>
/// <para>Examples: no JSON metadata registered for a body or result type, a request whose
/// <see cref="RestAttribute.Location"/> or <see cref="RestAttribute.BodyFormat"/> disagrees with the interfaces it
/// implements, a path that is not a valid URI, or no stream deserializer for a result type.</para>
/// <para><see cref="IRestClient.SendAsync{TRestRequest}(TRestRequest, CancellationToken)"/> lets it propagate
/// instead of turning it into a failure result: it is a programming error to fix, not an HTTP status to
/// handle, and reporting it as one (it used to surface as <c>405 Method Not Allowed</c> or
/// <c>500</c>) sent callers looking for a server problem.</para>
/// </remarks>
public class RestConfigurationException : InvalidOperationException
{
	/// <summary>
	/// Initializes a new instance of the <see cref="RestConfigurationException"/> class.
	/// </summary>
	public RestConfigurationException()
		: base("The REST request or response is not configured correctly.")
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="RestConfigurationException"/> class with the specified message.
	/// </summary>
	/// <param name="message">The message that describes the configuration error.</param>
	public RestConfigurationException(string? message)
		: base(message)
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="RestConfigurationException"/> class with the specified message
	/// and inner exception.
	/// </summary>
	/// <param name="message">The message that describes the configuration error.</param>
	/// <param name="innerException">The exception that revealed the configuration error.</param>
	public RestConfigurationException(string? message, Exception? innerException)
		: base(message, innerException)
	{
	}
}
