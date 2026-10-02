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

		Type valueType = typeToConvert.GetGenericArguments()[0];

		return CreateKnownConverter(valueType)
			?? OptionalJsonConverters.TryCreate(valueType)
			?? throw new NotSupportedException(
				$"'Optional<{CSharpName(valueType, qualified: true)}>' has no JSON converter: reference Xpandables.Net in the " +
				$"project that uses it so that its converter is generated (or call " +
				$"OptionalJsonConverters.Register<{CSharpName(valueType, qualified: false)}>()).");
	}

	// List<Money>[], Money?, Outer<Int32>.Inner rather than List`1[...]: the name a reader would write in C#.
	private static string CSharpName(Type type, bool qualified)
	{
		if (type.IsArray)
		{
			return CSharpName(type.GetElementType()!, qualified) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
		}

		return Nullable.GetUnderlyingType(type) is { } underlying
			? CSharpName(underlying, qualified) + "?"
			: Path(type, type.IsGenericType ? type.GetGenericArguments() : [], qualified);
	}

	// A nested type carries the type arguments of its declaring types first: each level writes its own share.
	private static string Path(Type type, Type[] arguments, bool qualified)
	{
		int inherited = type.DeclaringType?.GetGenericArguments().Length ?? 0;
		string name = type.Name;
		int tick = name.IndexOf('`', StringComparison.Ordinal);
		if (tick >= 0)
		{
			name = name[..tick];
		}

		Type[] own = arguments[inherited..];
		string self = own.Length == 0 ? name : name + "<" + string.Join(", ", own.Select(argument => CSharpName(argument, qualified))) + ">";

		return type.DeclaringType is { } declaring
			? Path(declaring, arguments[..inherited], qualified) + "." + self
			: qualified && !string.IsNullOrEmpty(type.Namespace) ? type.Namespace + "." + self : self;
	}

	/// <summary>
	/// Constructs a converter for the value types covered by <see cref="OptionalJsonContext"/>, returning
	/// <see langword="null"/> for anything else: every other <c>Optional&lt;T&gt;</c> is registered with
	/// <see cref="OptionalJsonConverters"/> by the code Xpandables.Generators generates in the assembly that uses it.
	/// </summary>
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
}
