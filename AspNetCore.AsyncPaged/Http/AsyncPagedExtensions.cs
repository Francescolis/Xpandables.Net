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
namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Provides extension methods for converting asynchronous paged enumerables to result objects suitable for
/// serialization or further processing.
/// </summary>
/// <remarks>These extension methods enable seamless transformation of asynchronous paged data sources into result
/// types that can be used in APIs or other layers requiring standardized result representations. The methods support
/// customization of serialization behavior through optional parameters.</remarks>
public static class AsyncPagedExtensions
{
	/// <summary>
	/// Converts the current enumerable sequence to an asynchronous paged result.
	/// </summary>
	/// <param name="enumerable">The asynchronous paged enumerable sequence to convert.</param>
	/// <param name="jsonSerializerContext">The JSON serializer context that provides the item type's metadata. Cannot be null.</param>
	/// <returns>An <see cref="IResult"/> instance that represents the asynchronous paged result of the sequence.</returns>
	/// <exception cref="ArgumentNullException">Thrown if <paramref name="enumerable"/> or <paramref name="jsonSerializerContext"/> is null.</exception>
	public static IResult ToResult<TResult>(
		this IAsyncPagedEnumerable<TResult> enumerable,
		IJsonSerializerContext jsonSerializerContext) =>
		new AsyncPagedResult<TResult>(enumerable, jsonSerializerContext);
}
