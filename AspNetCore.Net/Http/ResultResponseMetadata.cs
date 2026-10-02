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
using System.Results;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Metadata;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Describes what a result endpoint sends: the value of a <see cref="Result{TValue}"/>, not the result.
/// </summary>
/// <remarks>The Request Delegate Generator describes the returned type, but the result filter writes the value (or
/// problem details): left as is, OpenAPI documents would show the result's members as the response body. A <see cref="Result"/>
/// without value is described without a body. The failure statuses depend on the endpoint: declare them with
/// <c>Produces400BadRequest</c>… .</remarks>
internal static class ResultResponseMetadata
{
	internal static void Unwrap(EndpointBuilder endpoint)
	{
		IList<object> metadata = endpoint.Metadata;
		for (int index = 0; index < metadata.Count; index++)
		{
			if (metadata[index] is IProducesResponseTypeMetadata { Type: { } type } produces
				&& TryGetValueType(type, out Type? valueType))
			{
				// A string value is written as text (ResultHeaderWriter) unless the endpoint declares a non-JSON type.
				string[] contentTypes = valueType is null ? []
					: valueType == typeof(string) && produces.ContentTypes.All(ResultHeaderWriter.IsJson) ? ["text/plain"]
					: [.. produces.ContentTypes];

				metadata[index] = new ProducesResponseTypeMetadata(produces.StatusCode, valueType, contentTypes)
				{
					Description = produces.Description
				};
			}
		}
	}

	/// <summary>Whether <paramref name="type"/> is a result, and the type of its value (<see langword="null"/> for none).</summary>
	private static bool TryGetValueType(Type type, out Type? valueType)
	{
		valueType = null;
		if (type == typeof(Result))
		{
			return true;
		}

		if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Result<>))
		{
			valueType = type.GetGenericArguments()[0];
			return true;
		}

		return false;
	}
}
