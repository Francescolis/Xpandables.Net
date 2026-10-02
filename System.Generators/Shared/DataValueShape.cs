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
using Microsoft.CodeAnalysis;

namespace System.Generators;

/// <summary>
/// How a data value (<c>[System.Data.DataValue]</c>) wraps its primitive, read the same way by the data value generator
/// (to register it) and the data record generator (to map it as a column).
/// </summary>
/// <param name="Primitive">The wrapped scalar type.</param>
/// <param name="WrapFormat">The expression creating a value, with <c>{0}</c> for the primitive.</param>
/// <param name="ValueProperty">The public property holding the primitive.</param>
/// <param name="WrapMember">The constructor or factory <paramref name="WrapFormat"/> calls.</param>
/// <param name="ValueMember">The property <paramref name="ValueProperty"/> names.</param>
internal sealed record DataValueShape(ITypeSymbol Primitive, string WrapFormat, string ValueProperty, ISymbol WrapMember, IPropertySymbol ValueMember)
{
	/// <summary>The metadata name of <c>DataValueAttribute</c>.</summary>
	public const string AttributeMetadataName = "System.Data.DataValueAttribute";

	/// <summary>
	/// Reads the shape of <paramref name="type"/>: the primitive is the parameter of its single public one-parameter
	/// constructor, else of its single public static <c>From</c>/<c>Create</c> method returning the type; the value property
	/// is the public readable property of that type, preferring the one named like the parameter.
	/// </summary>
	/// <returns>The shape, or <see langword="null"/> when the type has no single scalar value.</returns>
	public static DataValueShape? Read(INamedTypeSymbol type)
	{
		string fullName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
		IParameterSymbol? parameter;
		string wrap;
		ISymbol wrapMember;

		IMethodSymbol[] constructors = [.. type.InstanceConstructors.Where(static constructor =>
			constructor.DeclaredAccessibility == Accessibility.Public && constructor.Parameters.Length == 1)];
		if (constructors.Length == 1)
		{
			parameter = constructors[0].Parameters[0];
			wrap = $"new {fullName}({{0}})";
			wrapMember = constructors[0];
		}
		else if (constructors.Length == 0)
		{
			IMethodSymbol[] factories = [.. type.GetMembers()
				.OfType<IMethodSymbol>()
				.Where(method => method.IsStatic
					&& method.DeclaredAccessibility == Accessibility.Public
					&& method.Name is "From" or "Create"
					&& method.Parameters.Length == 1
					&& SymbolEqualityComparer.Default.Equals(method.ReturnType, type))];
			if (factories.Length != 1)
			{
				return null;
			}

			parameter = factories[0].Parameters[0];
			wrap = $"{fullName}.{factories[0].Name}({{0}})";
			wrapMember = factories[0];
		}
		else
		{
			return null;
		}

		IPropertySymbol[] candidates = [.. type.GetMembers()
			.OfType<IPropertySymbol>()
			.Where(property => !property.IsStatic
				&& !property.IsIndexer
				&& property.DeclaredAccessibility == Accessibility.Public
				&& property.GetMethod is { DeclaredAccessibility: Accessibility.Public }
				&& SymbolEqualityComparer.Default.Equals(property.Type, parameter.Type))];
		IPropertySymbol? value = candidates.FirstOrDefault(property => string.Equals(property.Name, parameter.Name, StringComparison.OrdinalIgnoreCase))
			?? (candidates.Length == 1 ? candidates[0] : null);

		return value is null ? null : new DataValueShape(parameter.Type, wrap, value.Name, wrapMember, value);
	}

	/// <summary>Determines whether <paramref name="type"/> carries <c>[DataValue]</c> itself.</summary>
	public static bool IsDeclaredOn(ITypeSymbol type) =>
		type.GetAttributes().Any(static attribute => attribute.AttributeClass?.ToDisplayString() == AttributeMetadataName);

	/// <summary>
	/// Collects the fully qualified names of the types declared by <c>[assembly: DataValue(typeof(T))]</c> in the compilation
	/// and in every assembly it references.
	/// </summary>
	public static HashSet<string> DeclaredByAssemblies(Compilation compilation)
	{
		var names = new HashSet<string>(StringComparer.Ordinal);
		foreach (IAssemblySymbol assembly in compilation.SourceModule.ReferencedAssemblySymbols.Prepend(compilation.Assembly))
		{
			AddDeclaredBy(assembly, names);
		}

		return names;
	}

	/// <summary>The types <paramref name="assembly"/> declares data values with <c>[assembly: DataValue(typeof(T))]</c>.</summary>
	public static HashSet<string> DeclaredBy(IAssemblySymbol assembly)
	{
		var names = new HashSet<string>(StringComparer.Ordinal);
		AddDeclaredBy(assembly, names);
		return names;
	}

	private static void AddDeclaredBy(IAssemblySymbol assembly, HashSet<string> names)
	{
		foreach (AttributeData attribute in assembly.GetAttributes())
		{
			if (attribute.AttributeClass?.ToDisplayString() == AttributeMetadataName
				&& attribute.ConstructorArguments.Length == 1
				&& attribute.ConstructorArguments[0].Value is INamedTypeSymbol declared)
			{
				_ = names.Add(declared.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
			}
		}
	}
}
