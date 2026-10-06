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
using static System.Rests.RestSettings;

namespace System.Rests;

/// <summary>
/// Checks that a request's <see cref="RestAttribute.Location"/> and <see cref="RestAttribute.BodyFormat"/> agree
/// with the interfaces it implements, before anything is composed.
/// </summary>
/// <remarks>
/// A composer applies only when both the interface and the location flag are present, so a disagreement left
/// unchecked would be silent: an <see cref="IRestPathString"/> request without <see cref="Location.Path"/>
/// would go out with its <c>{placeholders}</c> in the URL, and an <see cref="IRestByteArray"/> request declared
/// with the <see cref="BodyFormat.String"/> format would go out without a body.
/// </remarks>
internal static class RestLocationValidation
{
	/// <summary>Whether <paramref name="location"/> includes <paramref name="flag"/>; unlike
	/// <see cref="Enum.HasFlag(Enum)"/>, it never boxes, whatever the tier the code runs at.</summary>
	internal static bool Includes(this Location location, Location flag) => (location & flag) == flag;

	/// <summary>
	/// Throws <see cref="RestConfigurationException"/> when <paramref name="request"/> and
	/// <paramref name="attribute"/> disagree.
	/// </summary>
	/// <remarks>
	/// <list type="bullet">
	/// <item>Every location interface the request implements needs its flag: <see cref="IRestPathString"/> →
	/// <see cref="Location.Path"/>, <see cref="IRestQueryString"/> → <see cref="Location.Query"/>,
	/// <see cref="IRestHeader"/> → <see cref="Location.Header"/>, <see cref="IRestCookie"/> →
	/// <see cref="Location.Cookie"/>, <see cref="IRestBasicAuthentication"/> → <see cref="Location.BasicAuth"/>, a
	/// body interface → <see cref="Location.Body"/> with a <see cref="RestAttribute.BodyFormat"/> one of them
	/// serves, and at most one body interface.</item>
	/// <item>A flag that is never a default — <see cref="Location.Path"/>, <see cref="Location.Header"/>,
	/// <see cref="Location.Cookie"/>, <see cref="Location.BasicAuth"/> — needs its interface.
	/// <see cref="Location.Query"/> and <see cref="Location.Body"/> are the defaults of the method attributes, so
	/// a request without parameters or without a body may carry them.</item>
	/// </list>
	/// Requests built with <see cref="RestRequestBuilder"/> compute their location from what they carry and are
	/// not checked.
	/// </remarks>
	internal static void Validate(IRestRequest request, RestAttribute attribute)
	{
		if (request is RequestBuilders.RestRequestDefinition)
		{
			return;
		}

		Location location = attribute.Location;

		Require(request is IRestPathString, location, Location.Path, nameof(IRestPathString), request);
		Require(request is IRestQueryString, location, Location.Query, nameof(IRestQueryString), request);
		Require(request is IRestHeader, location, Location.Header, nameof(IRestHeader), request);
		Require(request is IRestCookie, location, Location.Cookie, nameof(IRestCookie), request);
		Require(request is IRestBasicAuthentication, location, Location.BasicAuth, nameof(IRestBasicAuthentication), request);

		RequireInterface(request is IRestPathString, location, Location.Path, nameof(IRestPathString), request);
		RequireInterface(request is IRestHeader, location, Location.Header, nameof(IRestHeader), request);
		RequireInterface(request is IRestCookie, location, Location.Cookie, nameof(IRestCookie), request);
		RequireInterface(request is IRestBasicAuthentication, location, Location.BasicAuth, nameof(IRestBasicAuthentication), request);

		int bodyInterfaces = (request is IRestString ? 1 : 0) + (request is IRestPatch ? 1 : 0)
			+ (request is IRestByteArray ? 1 : 0) + (request is IRestMultipart ? 1 : 0)
			+ (request is IRestStream ? 1 : 0) + (request is IRestFormUrlEncoded ? 1 : 0);
		if (bodyInterfaces == 0)
		{
			return;
		}

		if (bodyInterfaces > 1)
		{
			throw new RestConfigurationException(
				$"The request '{request.GetType().Name}' implements several body interfaces ({string.Join(", ", BodyInterfaces(request))}), " +
				"but a request has one body; only one of them would be sent.");
		}

		if (!location.Includes(Location.Body))
		{
			throw new RestConfigurationException(
				$"The request '{request.GetType().Name}' implements a body interface, but the Location of its REST " +
				$"attribute ({location}) does not include {nameof(Location.Body)}; its body would not be sent.");
		}

		bool formatServed = attribute.BodyFormat switch
		{
			BodyFormat.String => request is IRestString or IRestPatch,
			BodyFormat.ByteArray => request is IRestByteArray,
			BodyFormat.Multipart => request is IRestMultipart,
			BodyFormat.Stream => request is IRestStream,
			BodyFormat.FormUrlEncoded => request is IRestFormUrlEncoded,
			_ => false
		};

		if (!formatServed)
		{
			throw new RestConfigurationException(
				$"The request '{request.GetType().Name}' declares the body format {attribute.BodyFormat}, but implements " +
				$"no interface that provides that format ({ExpectedInterface(attribute.BodyFormat)}); its body would " +
				"not be sent.");
		}
	}

	// Built only for the error message.
	private static string[] BodyInterfaces(IRestRequest request) =>
	[
		.. request is IRestString ? [nameof(IRestString)] : Array.Empty<string>(),
		.. request is IRestPatch ? [nameof(IRestPatch)] : Array.Empty<string>(),
		.. request is IRestByteArray ? [nameof(IRestByteArray)] : Array.Empty<string>(),
		.. request is IRestMultipart ? [nameof(IRestMultipart)] : Array.Empty<string>(),
		.. request is IRestStream ? [nameof(IRestStream)] : Array.Empty<string>(),
		.. request is IRestFormUrlEncoded ? [nameof(IRestFormUrlEncoded)] : Array.Empty<string>(),
	];

	/// <summary>Whether the request carries a part a composer writes into the message.</summary>
	internal static bool HasParts(IRestRequest request) =>
		request is IRestPathString or IRestQueryString or IRestHeader or IRestCookie or IRestBasicAuthentication
			or IRestString or IRestByteArray or IRestFormUrlEncoded or IRestMultipart or IRestStream or IRestPatch;

	private static void Require(bool implemented, Location location, Location flag, string interfaceName, IRestRequest request)
	{
		if (implemented && !location.Includes(flag))
		{
			throw new RestConfigurationException(
				$"The request '{request.GetType().Name}' implements {interfaceName}, but the Location of its REST " +
				$"attribute ({location}) does not include {flag}; the values it provides would not be sent.");
		}
	}

	private static void RequireInterface(bool implemented, Location location, Location flag, string interfaceName, IRestRequest request)
	{
		if (!implemented && location.Includes(flag))
		{
			throw new RestConfigurationException(
				$"The Location of the REST attribute of '{request.GetType().Name}' includes {flag}, but the request does " +
				$"not implement {interfaceName}, which provides the values for it.");
		}
	}

	private static string ExpectedInterface(BodyFormat format) => format switch
	{
		BodyFormat.String => $"{nameof(IRestString)} or {nameof(IRestPatch)}",
		BodyFormat.ByteArray => nameof(IRestByteArray),
		BodyFormat.Multipart => nameof(IRestMultipart),
		BodyFormat.Stream => nameof(IRestStream),
		BodyFormat.FormUrlEncoded => nameof(IRestFormUrlEncoded),
		_ => format.ToString()
	};
}
