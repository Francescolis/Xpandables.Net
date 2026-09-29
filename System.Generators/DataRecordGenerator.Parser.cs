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
using System.Generators;
using System.Threading;

using Microsoft.CodeAnalysis;

namespace System.Data;

public sealed partial class DataRecordGenerator
{
	/// <summary>Turns a <c>[DataRecord]</c> declaration into record models.</summary>
	private static class Parser
	{
		private const string KeyAttribute = "System.ComponentModel.DataAnnotations.KeyAttribute";
		private const string RequiredAttribute = "System.ComponentModel.DataAnnotations.RequiredAttribute";
		private const string TimestampAttribute = "System.ComponentModel.DataAnnotations.TimestampAttribute";
		private const string ConcurrencyCheckAttribute = "System.ComponentModel.DataAnnotations.ConcurrencyCheckAttribute";
		private const string TableAttribute = "System.ComponentModel.DataAnnotations.Schema.TableAttribute";
		private const string ColumnAttribute = "System.ComponentModel.DataAnnotations.Schema.ColumnAttribute";
		private const string NotMappedAttribute = "System.ComponentModel.DataAnnotations.Schema.NotMappedAttribute";
		private const string DatabaseGeneratedAttribute = "System.ComponentModel.DataAnnotations.Schema.DatabaseGeneratedAttribute";
		private const string MaybeNullAttribute = "System.Diagnostics.CodeAnalysis.MaybeNullAttribute";
		private const string SetsRequiredMembersAttribute = "System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute";

		private static readonly DiagnosticDescriptor _noConstructor = new(
			"XDR001",
			"Data record has no usable constructor",
			"'{0}' is a data record but has no public constructor the row reader can call",
			"Usage",
			DiagnosticSeverity.Error,
			isEnabledByDefault: true);

		private static readonly DiagnosticDescriptor _unsupportedColumn = new(
			"XDR002",
			"Data record column type not supported",
			"'{0}.{1}' has type '{2}', which is not a column type; mark it [NotMapped] or use a scalar type",
			"Usage",
			DiagnosticSeverity.Error,
			isEnabledByDefault: true);

		private static readonly DiagnosticDescriptor _unsupportedType = new(
			"XDR003",
			"Data record type not supported",
			"'{0}' cannot be a data record: {1}",
			"Usage",
			DiagnosticSeverity.Error,
			isEnabledByDefault: true);

		private static readonly DiagnosticDescriptor _invalidVersion = new(
			"XDR004",
			"Concurrency check column not supported",
			"'{0}.{1}' is a [ConcurrencyCheck] version number: {2}",
			"Usage",
			DiagnosticSeverity.Error,
			isEnabledByDefault: true);

		public static EquatableArray<RecordModel> Parse(GeneratorAttributeSyntaxContext context, CancellationToken cancellationToken)
		{
			Compilation compilation = context.SemanticModel.Compilation;
			var models = new List<RecordModel>();

			if (context.TargetSymbol is INamedTypeSymbol type)
			{
				models.Add(ParseType(type, compilation, type.Locations.FirstOrDefault(), cancellationToken));
			}
			else
			{
				// The assembly form: [assembly: DataRecord(typeof(T))].
				foreach (AttributeData attribute in context.Attributes)
				{
					if (attribute.ConstructorArguments.Length == 1 && attribute.ConstructorArguments[0].Value is INamedTypeSymbol declared)
					{
						models.Add(ParseType(declared, compilation, attribute.ApplicationSyntaxReference?.GetSyntax(cancellationToken).GetLocation(), cancellationToken));
					}
				}
			}

			return models.ToEquatableArray();
		}

		private static RecordModel ParseType(INamedTypeSymbol type, Compilation compilation, Location? location, CancellationToken cancellationToken)
		{
			cancellationToken.ThrowIfCancellationRequested();

			string fullName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
			string displayName = fullName.Replace("global::", string.Empty);
			var diagnostics = new List<DiagnosticInfo>();

			if (Unsupported(type, compilation) is { } reason)
			{
				diagnostics.Add(DiagnosticInfo.Create(_unsupportedType, location, displayName, reason));
				return Model([], [], hasParameterless: false, parameterlessIsUnsafe: false);
			}

			bool hasRequiredMembers = HasRequiredMembers(type);
			HashSet<string>? declaredValues = null;
			HashSet<string> DeclaredValues() => declaredValues ??= DataValueShape.DeclaredByAssemblies(compilation);
			List<ColumnModel> columns = ParseColumns(type, compilation, displayName, location, diagnostics, DeclaredValues);

			var constructors = new List<ConstructorModel>();
			bool hasParameterless = type.IsValueType;
			bool parameterlessIsUnsafe = false;
			foreach (IMethodSymbol constructor in type.InstanceConstructors)
			{
				if (constructor.DeclaredAccessibility != Accessibility.Public)
				{
					continue;
				}

				bool isUnsafe = !type.IsValueType && hasRequiredMembers && !HasAttribute(constructor, SetsRequiredMembersAttribute);
				if (constructor.Parameters.Length == 0)
				{
					hasParameterless = true;
					parameterlessIsUnsafe = isUnsafe;
					continue;
				}

				constructors.Add(new ConstructorModel(
					constructor.Parameters
						.Select(parameter => new ParameterModel(
							parameter.Name,
							parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
							columns.FindIndex(column => string.Equals(column.PropertyName, parameter.Name, StringComparison.OrdinalIgnoreCase)),
							ValueColumn(parameter.Type, DeclaredValues)))
						.ToEquatableArray(),
					isUnsafe));
			}

			if (!hasParameterless && constructors.Count == 0)
			{
				diagnostics.Add(DiagnosticInfo.Create(_noConstructor, location, displayName));
			}

			return Model(columns, constructors, hasParameterless, parameterlessIsUnsafe);

			RecordModel Model(List<ColumnModel> columns, List<ConstructorModel> constructors, bool hasParameterless, bool parameterlessIsUnsafe)
			{
				AttributeData? table = FindAttribute(type, TableAttribute);
				return new RecordModel(
					FullyQualifiedName: fullName,
					HintName: displayName + ".DataRecord.g.cs",
					SafeName: SafeIdentifier(displayName),
					IsValueType: type.IsValueType,
					Table: FirstString(table) ?? type.Name,
					Schema: NamedString(table, "Schema"),
					Columns: columns.ToEquatableArray(),
					Constructors: constructors.ToEquatableArray(),
					HasParameterlessConstructor: hasParameterless,
					ParameterlessIsUnsafe: parameterlessIsUnsafe,
					Diagnostics: diagnostics.ToEquatableArray());
			}
		}

		private static List<ColumnModel> ParseColumns(
			INamedTypeSymbol type,
			Compilation compilation,
			string displayName,
			Location? location,
			List<DiagnosticInfo> diagnostics,
			Func<HashSet<string>> declaredValues)
		{
			// Public instance properties with a public getter, most-derived first, as reflection lists them; a property
			// that overrides or hides a base one is taken once.
			var properties = new List<IPropertySymbol>();
			var names = new HashSet<string>(StringComparer.Ordinal);
			for (INamedTypeSymbol? current = type; current is not null && current.SpecialType != SpecialType.System_Object && current.SpecialType != SpecialType.System_ValueType; current = current.BaseType)
			{
				foreach (IPropertySymbol property in current.GetMembers().OfType<IPropertySymbol>())
				{
					if (property.DeclaredAccessibility == Accessibility.Public
						&& !property.IsStatic
						&& !property.IsIndexer
						&& property.GetMethod is { DeclaredAccessibility: Accessibility.Public }
						&& !HasAttribute(property, NotMappedAttribute)
						&& names.Add(property.Name))
					{
						properties.Add(property);
					}
				}
			}

			bool anyKey = properties.Any(static property => HasAttribute(property, KeyAttribute));
			var columns = new List<ColumnModel>(properties.Count);

			foreach (IPropertySymbol property in properties)
			{
				Location? propertyLocation = property.Locations.FirstOrDefault() ?? location;
				ITypeSymbol propertyType = property.Type;

				ValueColumnModel? value = ColumnTypes.IsScalar(propertyType) ? null : ValueColumn(propertyType, declaredValues);
				if (value is null && !ColumnTypes.IsScalar(propertyType))
				{
					diagnostics.Add(DiagnosticInfo.Create(_unsupportedColumn, propertyLocation, displayName, property.Name, propertyType.ToDisplayString()));
				}

				AttributeData? column = FindAttribute(property, ColumnAttribute);
				bool isTimestamp = HasAttribute(property, TimestampAttribute);
				bool isVersion = !isTimestamp && HasAttribute(property, ConcurrencyCheckAttribute);

				if (isVersion)
				{
					string? problem = propertyType.SpecialType is not (SpecialType.System_Int32 or SpecialType.System_Int64)
						? "its type must be int or long"
						: property.SetMethod is null || property.SetMethod.IsInitOnly
							? "it needs a set accessor"
							: type.IsValueType
								? "a struct record is copied, so its version cannot be incremented"
								: null;
					if (problem is not null)
					{
						diagnostics.Add(DiagnosticInfo.Create(_invalidVersion, propertyLocation, displayName, property.Name, problem));
					}
				}

				SetterKind setter = property.SetMethod is not { } setMethod
					? SetterKind.None
					: !setMethod.IsInitOnly && compilation.IsSymbolAccessibleWithin(setMethod, compilation.Assembly)
						? SetterKind.Direct
						: SetterKind.UnsafeAccessor;

				columns.Add(new ColumnModel(
					PropertyName: property.Name,
					ColumnName: FirstString(column) ?? property.Name,
					TypeName: propertyType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					SqlTypeName: NamedString(column, "TypeName"),
					IsNullable: IsNullable(property),
					IsKey: anyKey ? HasAttribute(property, KeyAttribute) : string.Equals(property.Name, "Id", StringComparison.OrdinalIgnoreCase),
					Generation: isTimestamp ? "RowVersion" : Generation(property),
					IsConcurrencyToken: isTimestamp || isVersion,
					IsVersion: isVersion,
					Setter: setter,
					DeclaringType: property.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					Value: value));
			}

			return columns;
		}

		private static string? Unsupported(INamedTypeSymbol type, Compilation compilation)
		{
			if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct))
			{
				return "it must be a class or a struct";
			}

			for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
			{
				if (current.IsGenericType)
				{
					return "generic types are not supported";
				}
			}

			if (type.IsAbstract || type.IsStatic)
			{
				return "the type must be concrete and instantiable";
			}

			return type.IsFileLocal || !compilation.IsSymbolAccessibleWithin(type, compilation.Assembly)
				? "generated code in its assembly cannot access it"
				: null;
		}

		// The reflection mapper's rule: [Required] is not null; a value type is nullable when it is Nullable<T>; a
		// reference type unless annotated not-null (oblivious counts as nullable).
		private static bool IsNullable(IPropertySymbol property)
		{
			if (HasAttribute(property, RequiredAttribute))
			{
				return false;
			}

			if (property.Type.IsValueType)
			{
				return property.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
			}

			return property.NullableAnnotation != NullableAnnotation.NotAnnotated || HasAttribute(property, MaybeNullAttribute);
		}

		private static string Generation(IPropertySymbol property) =>
			FindAttribute(property, DatabaseGeneratedAttribute) is { ConstructorArguments.Length: 1 } generated
				&& generated.ConstructorArguments[0].Value is int option
				? option switch
				{
					1 => "Identity",
					2 => "Computed",
					_ => "None",
				}
				: "None";

		/// <summary>
		/// Reads the data value <paramref name="type"/> holds (<c>[DataValue]</c> on the type, or on an assembly of the
		/// compilation), or <see langword="null"/> when it is not a data value with a column-typed primitive.
		/// </summary>
		private static ValueColumnModel? ValueColumn(ITypeSymbol type, Func<HashSet<string>> declaredValues)
		{
			bool nullableStruct = type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T };
			if ((nullableStruct ? ((INamedTypeSymbol)type).TypeArguments[0] : type) is not INamedTypeSymbol candidate
				|| ColumnTypes.IsScalar(candidate))
			{
				return null;
			}

			string name = candidate.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
			if (!DataValueShape.IsDeclaredOn(candidate) && !declaredValues().Contains(name))
			{
				return null;
			}

			if (DataValueShape.Read(candidate) is not DataValueShape shape
				|| !ColumnTypes.IsValuePrimitive(shape.Primitive)
				|| DataValueShape.IsDeclaredOn(shape.Primitive))
			{
				return null;
			}

			string primitive = shape.Primitive.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
			bool liftPrimitive = nullableStruct
				&& shape.Primitive.IsValueType
				&& shape.Primitive.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T;
			return new ValueColumnModel(
				name,
				primitive,
				liftPrimitive ? primitive + "?" : primitive,
				shape.WrapFormat,
				shape.ValueProperty,
				!candidate.IsValueType,
				nullableStruct);
		}

		private static bool HasRequiredMembers(INamedTypeSymbol type)
		{
			for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
			{
				if (current.GetMembers().Any(static member => member is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true }))
				{
					return true;
				}
			}

			return false;
		}

		private static AttributeData? FindAttribute(ISymbol symbol, string metadataName) =>
			symbol.GetAttributes().FirstOrDefault(attribute => attribute.AttributeClass?.ToDisplayString() == metadataName);

		private static bool HasAttribute(ISymbol symbol, string metadataName) => FindAttribute(symbol, metadataName) is not null;

		private static string? FirstString(AttributeData? attribute) =>
			attribute is { ConstructorArguments.Length: > 0 } ? attribute.ConstructorArguments[0].Value as string : null;

		private static string? NamedString(AttributeData? attribute, string name) =>
			attribute?.NamedArguments.FirstOrDefault(argument => argument.Key == name).Value.Value as string;

		private static string SafeIdentifier(string name)
		{
			char[] characters = name.ToCharArray();
			for (int i = 0; i < characters.Length; i++)
			{
				if (!char.IsLetterOrDigit(characters[i]))
				{
					characters[i] = '_';
				}
			}

			return new string(characters);
		}
	}
}
