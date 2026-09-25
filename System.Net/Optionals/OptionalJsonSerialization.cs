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
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace System.Optionals;

/// <summary>
/// JSON converter for Optional&lt;T&gt; that provides clean serialization - empty optionals become null, 
/// non-empty optionals serialize as their value directly.
/// </summary>
/// <typeparam name="T">The type of the optional value.</typeparam>
public sealed class OptionalJsonConverter<T> : JsonConverter<Optional<T>>
{
    private Tuple<JsonSerializerOptions, JsonTypeInfo<T>>? _typeInfo;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public override Optional<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(typeToConvert);
        ArgumentNullException.ThrowIfNull(options);

        if (reader.TokenType == JsonTokenType.Null)
        {
            return Optional.Empty<T>();
        }

        T? valueT = JsonSerializer.Deserialize(ref reader, GetTypeInfo(options));

        return valueT is not null ? Optional.Some(valueT) : Optional.Empty<T>();
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public override void Write(Utf8JsonWriter writer, Optional<T> value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(options);

        if (value.IsEmpty)
        {
            writer.WriteNullValue();
            return;
        }

        JsonSerializer.Serialize(writer, value.Value, GetTypeInfo(options));
    }

    // The value's JsonTypeInfo comes from the caller's options when their resolver knows T, and from
    // OptionalJsonContext otherwise, so a user context only has to declare the types it adds. A converter
    // created by the factory is cached per options, but a converter instance added to Converters by hand
    // can be shared, so the cache is keyed on the options it was resolved for (held in one reference so
    // the pair is read and written atomically).
    private JsonTypeInfo<T> GetTypeInfo(JsonSerializerOptions options)
    {
        Tuple<JsonSerializerOptions, JsonTypeInfo<T>>? cache = _typeInfo;
        if (cache is not null && ReferenceEquals(cache.Item1, options))
        {
            return cache.Item2;
        }

        JsonTypeInfo? typeInfo = options.TryGetTypeInfo(typeof(T), out JsonTypeInfo? resolved)
            ? resolved
            : OptionalJsonContext.Default.GetTypeInfo(typeof(T));

        if (typeInfo is not JsonTypeInfo<T> typed)
        {
            throw new JsonException($"No type info found for type {typeof(T)}.");
        }

        _typeInfo = Tuple.Create(options, typed);
        return typed;
    }
}

/// <summary>
/// Source generation context for Optional types, optimized for .NET 10 AOT scenarios.
/// Use this with JsonSerializerOptions.TypeInfoResolver for optimal performance.
/// </summary>
/// <remarks>
/// <see cref="OptionalJsonConverter{T}"/> resolves the wrapped value's metadata from the caller's options
/// first and falls back to this context, so the primitive types declared here work from any context that
/// declares <see cref="OptionalJsonConverterFactory"/> in its converters. A custom value type
/// <c>T</c> has to be declared with <c>[JsonSerializable]</c> on the caller's own context.
/// </remarks>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNameCaseInsensitive = true,
    UseStringEnumConverter = true,
    Converters = [typeof(OptionalJsonConverterFactory)])]
// Optional types
[JsonSerializable(typeof(Optional<string>))]
[JsonSerializable(typeof(Optional<int>))]
[JsonSerializable(typeof(Optional<long>))]
[JsonSerializable(typeof(Optional<float>))]
[JsonSerializable(typeof(Optional<short>))]
[JsonSerializable(typeof(Optional<double>))]
[JsonSerializable(typeof(Optional<decimal>))]
[JsonSerializable(typeof(Optional<ushort>))]
[JsonSerializable(typeof(Optional<byte>))]
[JsonSerializable(typeof(Optional<bool>))]
[JsonSerializable(typeof(Optional<DateTime>))]
[JsonSerializable(typeof(Optional<DateTimeOffset>))]
[JsonSerializable(typeof(Optional<Guid>))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(float))]
[JsonSerializable(typeof(short))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(decimal))]
[JsonSerializable(typeof(ushort))]
[JsonSerializable(typeof(byte))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(DateTime))]
[JsonSerializable(typeof(DateTimeOffset))]
[JsonSerializable(typeof(Guid))]
public partial class OptionalJsonContext : JsonSerializerContext { }