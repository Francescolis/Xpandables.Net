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
using System.Text.Json;

namespace System.Events.Data;

/// <summary>
/// The JSON half of the event converters: writes a value by its runtime type and reads it back by its type or its cache
/// name, through the application's serializer context.
/// </summary>
/// <remarks><c>JsonSerializerOptions.GetTypeInfo</c> (behind <see cref="IJsonSerializerContext.ResolveJsonTypeInfo"/>)
/// already caches the type information.</remarks>
internal sealed class JsonEventPayload(ICacheTypeResolver typeResolver, IJsonSerializerContext context)
{
	private readonly ICacheTypeResolver _typeResolver = typeResolver ?? throw new ArgumentNullException(nameof(typeResolver));
	private readonly IJsonSerializerContext _context = context ?? throw new ArgumentNullException(nameof(context));

	/// <summary>Writes the value by its runtime type.</summary>
	public string Write(object value) =>
		JsonSerializer.Serialize(value, _context.ResolveJsonTypeInfo(value.GetType()));

	/// <summary>Reads a value of the type registered under <paramref name="eventName"/>.</summary>
	public object Read(string eventName, string data) => Read(_typeResolver.Resolve(eventName), data);

	/// <summary>Reads a value of <paramref name="type"/>.</summary>
	public object Read(Type type, string data) =>
		JsonSerializer.Deserialize(data, _context.ResolveJsonTypeInfo(type))
			?? throw new InvalidOperationException($"Failed to deserialize the event data to {type.Name}.");

	/// <summary>The type registered under <paramref name="eventName"/>, or <see langword="null"/>.</summary>
	public Type? TryResolve(string eventName) => _typeResolver.TryResolve(eventName);
}
