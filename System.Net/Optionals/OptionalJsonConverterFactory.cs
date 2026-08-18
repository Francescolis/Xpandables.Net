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
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace System.Optionals;

/// <summary>
/// JSON converter factory for Optional&lt;T&gt; types, providing AOT-compatible serialization for .NET 10.
/// </summary>
/// <remarks>
/// <para>
/// This factory handles conversion for all Optional&lt;T&gt; types.
/// It creates generic converters that delegate to the TypeInfoResolver for actual serialization.
/// </para>
/// <para>
/// Primitive types are handled via <see cref="OptionalJsonContext"/>, while custom types
/// should be registered in a source-generated JsonSerializerContext in the consuming project.
/// </para>
/// <para>
/// <strong>Usage:</strong>
/// </para>
/// <code>
/// var options = new JsonSerializerOptions
/// {
///     Converters = { new OptionalJsonConverterFactory() },
///     TypeInfoResolver = JsonTypeInfoResolver.Combine(
///         OptionalJsonContext.Default,
///         MyCustomContext.Default)
/// };
/// </code>
/// </remarks>
public sealed partial class OptionalJsonConverterFactory : JsonConverterFactory
{
    /// <inheritdoc/>
    public override bool CanConvert(Type typeToConvert)
    {
        ArgumentNullException.ThrowIfNull(typeToConvert);

        if (!typeToConvert.IsGenericType)
        {
            return false;
        }

        Type genericTypeDef = typeToConvert.GetGenericTypeDefinition();
        return genericTypeDef == typeof(Optional<>);
    }

    /// <inheritdoc/>
    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(typeToConvert);
        ArgumentNullException.ThrowIfNull(options);

        if (options.TypeInfoResolverChain.FirstOrDefault(static resolver =>
            resolver is OptionalJsonContext) is null)
        {
            options.TypeInfoResolverChain.Add(OptionalJsonContext.Default);
        }

        Type valueType = typeToConvert.GetGenericArguments()[0];

        return CreateKnownConverter(valueType) ?? CreateDynamicConverter(valueType);
    }

    /// <summary>
    /// Constructs a converter for the value types covered by <see cref="OptionalJsonContext"/> without
    /// reflection, returning <see langword="null"/> for anything else.
    /// </summary>
    /// <remarks>
    /// Every entry here is a value type. <c>MakeGenericType</c> over a value type argument needs a
    /// distinct generic instantiation, which NativeAOT can only provide if that instantiation is
    /// statically reachable — so the reflective path in <see cref="CreateDynamicConverter"/> throws for
    /// exactly these types unless something else in the program already forced them into existence.
    /// Naming them here makes them reachable by construction and keeps the common cases off that path.
    /// Reference types are absent deliberately: they share one canonical instantiation and the reflective
    /// path handles them correctly under AOT.
    /// </remarks>
    private static JsonConverter? CreateKnownConverter(Type valueType) =>
        valueType == typeof(int) ? new OptionalJsonConverter<int>()
        : valueType == typeof(long) ? new OptionalJsonConverter<long>()
        : valueType == typeof(short) ? new OptionalJsonConverter<short>()
        : valueType == typeof(float) ? new OptionalJsonConverter<float>()
        : valueType == typeof(double) ? new OptionalJsonConverter<double>()
        : valueType == typeof(decimal) ? new OptionalJsonConverter<decimal>()
        : valueType == typeof(ushort) ? new OptionalJsonConverter<ushort>()
        : valueType == typeof(byte) ? new OptionalJsonConverter<byte>()
        : valueType == typeof(bool) ? new OptionalJsonConverter<bool>()
        : valueType == typeof(DateTime) ? new OptionalJsonConverter<DateTime>()
        : valueType == typeof(DateTimeOffset) ? new OptionalJsonConverter<DateTimeOffset>()
        : valueType == typeof(Guid) ? new OptionalJsonConverter<Guid>()
        : null;

    /// <summary>
    /// Constructs a converter reflectively for a value type not covered by <see cref="OptionalJsonContext"/>.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// The runtime could not build the converter — under NativeAOT this means the
    /// <c>Optional&lt;T&gt;</c> instantiation was never statically reachable.
    /// </exception>
    [UnconditionalSuppressMessage("AOT", "IL3050:Calling members annotated with 'RequiresDynamicCodeAttribute' may break functionality when AOT compiling.",
        Justification = "Reached only for types outside OptionalJsonContext. Reference-type arguments " +
            "share a canonical instantiation and are safe under AOT; a value-type argument that was never " +
            "statically reachable throws, and is translated below into a message naming the type and the " +
            "fix. The failure is therefore diagnosable rather than silent.")]
    private static JsonConverter CreateDynamicConverter(Type valueType)
    {
        try
        {
            Type converterType = typeof(OptionalJsonConverter<>).MakeGenericType(valueType);
            return (JsonConverter)Activator.CreateInstance(converterType)!;
        }
        catch (Exception exception) when (exception is PlatformNotSupportedException or NotSupportedException)
        {
            throw new NotSupportedException(
                $"No JSON converter could be constructed for 'Optional<{valueType}>'. Under Native AOT a " +
                $"converter for a value type has to be statically reachable. Register " +
                $"'Optional<{valueType}>' with [JsonSerializable] on a source-generated " +
                $"JsonSerializerContext and add that context to the options' TypeInfoResolverChain.",
                exception);
        }
    }
}
