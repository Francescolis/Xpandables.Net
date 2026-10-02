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
using System.Collections.Immutable;
using System.Generators;
using System.Globalization;
using System.Threading;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace System.ComponentModel.DataAnnotations;

public sealed partial class ValidatorGenerator
{
	/// <summary>Turns one class or record declaration into the value-equatable <see cref="TypeModel"/>.</summary>
	private static class Parser
	{
		internal const string RequiresValidationName = "System.ComponentModel.DataAnnotations.IRequiresValidation";
		private const string ValidatorName = "System.ComponentModel.DataAnnotations.IValidator`1";
		private const string CompositeValidatorName = "System.ComponentModel.DataAnnotations.ICompositeValidator`1";
		private const string ValidationAttributeName = "System.ComponentModel.DataAnnotations.ValidationAttribute";
		private const string ValidatableObjectName = "System.ComponentModel.DataAnnotations.IValidatableObject";
		private const string DisplayAttributeName = "System.ComponentModel.DataAnnotations.DisplayAttribute";
		private const string AttributeUsageName = "System.AttributeUsageAttribute";

		private static readonly SymbolDisplayFormat NameFormat = SymbolDisplayFormat.FullyQualifiedFormat;

		public static TypeModel? Parse(GeneratorSyntaxContext context, CancellationToken cancellationToken)
		{
			Compilation compilation = context.SemanticModel.Compilation;

			// Without the contracts (Xpandables.Validations not referenced) nothing is validated; the assembly that
			// declares them generates nothing.
			if (compilation.GetTypeByMetadataName(RequiresValidationName) is not { } requiresValidation
				|| SymbolEqualityComparer.Default.Equals(requiresValidation.ContainingAssembly, compilation.Assembly)
				|| compilation.GetTypeByMetadataName(ValidationAttributeName) is not { } validationAttribute)
			{
				return null;
			}

			if (context.SemanticModel.GetDeclaredSymbol(context.Node, cancellationToken) is not INamedTypeSymbol { TypeKind: TypeKind.Class } type)
			{
				return null;
			}

			// A partial type is parsed once, from its first declaration that the syntax filter passes.
			ImmutableArray<SyntaxReference> declarations = type.DeclaringSyntaxReferences;
			if (declarations.Length > 1
				&& declarations.Select(declaration => declaration.GetSyntax(cancellationToken)).First(IsCandidate) != context.Node)
			{
				return null;
			}

			if (type.IsAbstract || type.IsStatic)
			{
				return null;
			}

			Known known = new(
				validationAttribute,
				compilation.GetTypeByMetadataName(ValidatableObjectName),
				compilation.GetTypeByMetadataName(DisplayAttributeName),
				compilation.GetTypeByMetadataName(AttributeUsageName));

			ImmutableArray<DiagnosticInfo>.Builder diagnostics = ImmutableArray.CreateBuilder<DiagnosticInfo>();
			Location? location = type.Locations.FirstOrDefault();
			string name = type.ToDisplayString();
			bool generic = HasTypeParameters(type);
			bool accessible = IsAccessible(type, compilation);

			// CS0619, which no pragma suppresses: the generated code cannot name the type.
			string? notRegistered = !accessible ? InaccessibleReason
				: System.Generators.Usage.IsErrorObsolete(type) ? "it is [Obsolete] as an error, which generated code cannot reference"
				: null;

			ValidatedTypeModel? validated = null;
			if (type.AllInterfaces.Contains(requiresValidation, SymbolEqualityComparer.Default))
			{
				if (generic || notRegistered is not null)
				{
					// A type with rules the generated code cannot name is reported; one without rules needs nothing.
					if (HasRules(type, known))
					{
						diagnostics.Add(generic
							? DiagnosticInfo.Create(GenericNotRegistered, location, name)
							: DiagnosticInfo.Create(NotRegistered, location, name, notRegistered!));
					}
				}
				else
				{
					validated = Validated(type, compilation, known, diagnostics, cancellationToken);
				}
			}

			ImmutableArray<ValidatorClassModel>.Builder validators = ImmutableArray.CreateBuilder<ValidatorClassModel>();
			if (compilation.GetTypeByMetadataName(ValidatorName) is { } validatorContract)
			{
				INamedTypeSymbol? compositeContract = compilation.GetTypeByMetadataName(CompositeValidatorName);
				INamedTypeSymbol[] contracts = [.. type.AllInterfaces.Where(contract =>
					SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, validatorContract)
					&& contract.TypeArguments[0] is not ITypeParameterSymbol)];

				bool composite = compositeContract is not null
					&& type.AllInterfaces.Any(contract => SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, compositeContract));

				if (contracts.Length > 0 && !composite)
				{
					if (generic)
					{
						diagnostics.Add(DiagnosticInfo.Create(GenericNotRegistered, location, name));
					}
					else if (notRegistered is not null)
					{
						diagnostics.Add(DiagnosticInfo.Create(NotRegistered, location, name, notRegistered));
					}
					else if (contracts.Any(contract =>
						!Reachability.IsReachable(contract.TypeArguments[0], compilation) || System.Generators.Usage.IsErrorObsolete(contract.TypeArguments[0])))
					{
						diagnostics.Add(DiagnosticInfo.Create(NotRegistered, location, name, "a validated type cannot be referenced by generated code"));
					}
					else if (!type.InstanceConstructors.Any(constructor => constructor.DeclaredAccessibility == Accessibility.Public))
					{
						diagnostics.Add(DiagnosticInfo.Create(NotRegistered, location, name, "the container needs a public constructor"));
					}
					else
					{
						string implementation = type.ToDisplayString(NameFormat);
						foreach (INamedTypeSymbol contract in contracts)
						{
							validators.Add(new ValidatorClassModel(
								contract.TypeArguments[0].ToDisplayString(NameFormat),
								implementation,
								System.Generators.Usage.SuppressedIds(type).Items.Concat(System.Generators.Usage.SuppressedIds(contract.TypeArguments[0]).Items).ToEquatableArray()));
						}
					}
				}
			}

			return validated is null && validators.Count == 0 && diagnostics.Count == 0
				? null
				: new TypeModel(validated, validators.ToEquatableArray(), diagnostics.ToEquatableArray());
		}

		private const string InaccessibleReason = "it is not accessible from generated code; make it internal or public";

		/// <summary>Whether <paramref name="type"/> declares DataAnnotations rules (cheaply: for a diagnostic only).</summary>
		private static bool HasRules(INamedTypeSymbol type, Known known)
		{
			if ((known.ValidatableObject is not null && type.AllInterfaces.Contains(known.ValidatableObject, SymbolEqualityComparer.Default))
				|| TypeAttributes(type, known).Any(attribute => Derives(attribute.AttributeClass, known.ValidationAttribute)))
			{
				return true;
			}

			// Inherited properties too: a type whose rules all come from its base is validated by them.
			for (INamedTypeSymbol? current = type; current is not null && current.SpecialType != SpecialType.System_Object; current = current.BaseType)
			{
				if (current.GetMembers().OfType<IPropertySymbol>().Any(property =>
					PropertyAttributes(property, known).Any(attribute => Derives(attribute.AttributeClass, known.ValidationAttribute))))
				{
					return true;
				}
			}

			return false;
		}

		private static ValidatedTypeModel? Validated(
			INamedTypeSymbol type,
			Compilation compilation,
			Known known,
			ImmutableArray<DiagnosticInfo>.Builder diagnostics,
			CancellationToken cancellationToken)
		{
			bool rebuilt = true;
			string typeName = type.ToDisplayString();
			List<PropertyModel> properties = [];
			HashSet<string> seen = new(StringComparer.Ordinal);

			// The most derived type first, declaration order within a type, each name once (the most derived
			// declaration): the properties Validator.TryValidateObject sees through TypeDescriptor (a parity test checks it).
			for (INamedTypeSymbol? current = type; current is not null && current.SpecialType != SpecialType.System_Object; current = current.BaseType)
			{
				foreach (ISymbol member in current.GetMembers())
				{
					cancellationToken.ThrowIfCancellationRequested();

					if (member is not IPropertySymbol { IsStatic: false, IsIndexer: false, DeclaredAccessibility: Accessibility.Public, GetMethod.DeclaredAccessibility: Accessibility.Public } property
						|| !seen.Add(property.Name))
					{
						continue;
					}

					List<AttributeData> attributes = PropertyAttributes(property, known);
					bool own = SymbolEqualityComparer.Default.Equals(current, type);
					List<string> rules = [];
					foreach (AttributeData attribute in attributes.Where(attribute => Derives(attribute.AttributeClass, known.ValidationAttribute)))
					{
						if (Render(attribute, compilation) is { } creation)
						{
							rules.Add(creation);
						}
						else
						{
							rebuilt = false;
							diagnostics.Add(Unbuildable(attribute, type, typeName, own));
						}
					}

					if (rules.Count > 0)
					{
						properties.Add(new PropertyModel(property.Name, Display(attributes, type, typeName, own, known, compilation, diagnostics, ref rebuilt), rules.ToEquatableArray()));
					}
				}
			}

			List<AttributeData> typeAttributes = TypeAttributes(type, known);
			List<string> typeRules = [];
			foreach (AttributeData attribute in typeAttributes.Where(attribute => Derives(attribute.AttributeClass, known.ValidationAttribute)))
			{
				if (Render(attribute, compilation) is { } creation)
				{
					typeRules.Add(creation);
				}
				else
				{
					rebuilt = false;
					diagnostics.Add(Unbuildable(attribute, type, typeName, own: type.GetAttributes().Contains(attribute)));
				}
			}

			DisplayModel? typeDisplay = Display(typeAttributes, type, typeName, own: true, known, compilation, diagnostics, ref rebuilt);

			bool validatable = known.ValidatableObject is not null
				&& type.AllInterfaces.Contains(known.ValidatableObject, SymbolEqualityComparer.Default);

			if (!rebuilt || (properties.Count == 0 && typeRules.Count == 0 && !validatable))
			{
				return null;
			}

			return new ValidatedTypeModel(
				type.ToDisplayString(NameFormat),
				Identifiers.Safe(typeName) + "AttributeValidator",
				type.Name,
				typeDisplay,
				properties.ToEquatableArray(),
				typeRules.ToEquatableArray(),
				validatable,
				System.Generators.Usage.SuppressedIds(type));
		}

		/// <summary>A property's attributes, with those its overridden declarations pass on (inheritable, and only when
		/// the class allows several or the derived declaration does not repeat it).</summary>
		private static List<AttributeData> PropertyAttributes(IPropertySymbol property, Known known)
		{
			List<AttributeData> attributes = [.. property.GetAttributes()];

			for (IPropertySymbol? overridden = property.OverriddenProperty; overridden is not null; overridden = overridden.OverriddenProperty)
			{
				AddInherited(attributes, overridden.GetAttributes(), known);
			}

			return attributes;
		}

		/// <summary>A type's attributes, with those its base types pass on.</summary>
		private static List<AttributeData> TypeAttributes(INamedTypeSymbol type, Known known)
		{
			List<AttributeData> attributes = [.. type.GetAttributes()];

			for (INamedTypeSymbol? current = type.BaseType; current is not null && current.SpecialType != SpecialType.System_Object; current = current.BaseType)
			{
				AddInherited(attributes, current.GetAttributes(), known);
			}

			return attributes;
		}

		private static void AddInherited(List<AttributeData> attributes, ImmutableArray<AttributeData> inherited, Known known)
		{
			foreach (AttributeData attribute in inherited)
			{
				(bool isInherited, bool allowMultiple) = Usage(attribute.AttributeClass, known);
				if (isInherited
					&& (allowMultiple || !attributes.Any(existing => SymbolEqualityComparer.Default.Equals(existing.AttributeClass, attribute.AttributeClass))))
				{
					attributes.Add(attribute);
				}
			}
		}

		/// <summary>The <c>[AttributeUsage]</c> of an attribute class (its own or inherited); the defaults otherwise.</summary>
		private static (bool Inherited, bool AllowMultiple) Usage(INamedTypeSymbol? attributeClass, Known known)
		{
			for (INamedTypeSymbol? current = attributeClass; current is not null; current = current.BaseType)
			{
				if (current.GetAttributes().FirstOrDefault(attribute => SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, known.AttributeUsage)) is { } usage)
				{
					bool inherited = true;
					bool allowMultiple = false;
					foreach (KeyValuePair<string, TypedConstant> named in usage.NamedArguments)
					{
						if (named.Key == "Inherited" && named.Value.Value is bool isInherited)
						{
							inherited = isInherited;
						}
						else if (named.Key == "AllowMultiple" && named.Value.Value is bool isMultiple)
						{
							allowMultiple = isMultiple;
						}
					}

					return (inherited, allowMultiple);
				}
			}

			return (true, false);
		}

		/// <summary>The <c>[Display]</c> attribute among <paramref name="attributes"/>: the one ValidationContext.DisplayName
		/// reads (<c>[DisplayName]</c> is not, the parity test shows). One the generated code cannot rebuild is reported
		/// (XVA003): falling back to the member name would change the messages silently.</summary>
		private static DisplayModel? Display(
			List<AttributeData> attributes,
			INamedTypeSymbol type,
			string typeName,
			bool own,
			Known known,
			Compilation compilation,
			ImmutableArray<DiagnosticInfo>.Builder diagnostics,
			ref bool rebuilt)
		{
			if (attributes.FirstOrDefault(attribute => Derives(attribute.AttributeClass, known.DisplayAttribute)) is not { } display)
			{
				return null;
			}

			if (Render(display, compilation) is { } creation)
			{
				return new DisplayModel(creation);
			}

			rebuilt = false;
			diagnostics.Add(Unbuildable(display, type, typeName, own));
			return null;
		}

		/// <summary>The C# expression that rebuilds <paramref name="attribute"/>, or null when generated code cannot.</summary>
		private static string? Render(AttributeData attribute, Compilation compilation)
		{
			if (attribute.AttributeClass is not { } attributeClass
				|| attribute.AttributeConstructor is not { } constructor
				|| !Reachability.IsReachable(attributeClass, compilation)
				|| !compilation.IsSymbolAccessibleWithin(constructor, compilation.Assembly))
			{
				return null;
			}

			List<string> arguments = [];
			foreach (TypedConstant argument in attribute.ConstructorArguments)
			{
				if (Render(argument, compilation) is not { } rendered)
				{
					return null;
				}

				arguments.Add(rendered);
			}

			List<string> named = [];
			foreach (KeyValuePair<string, TypedConstant> argument in attribute.NamedArguments)
			{
				ISymbol? member = attributeClass.GetMembers(argument.Key).FirstOrDefault()
					?? attributeClass.BaseType?.GetMembers(argument.Key).FirstOrDefault();
				for (INamedTypeSymbol? current = attributeClass.BaseType; member is null && current is not null; current = current.BaseType)
				{
					member = current.GetMembers(argument.Key).FirstOrDefault();
				}

				bool settable = member switch
				{
					IPropertySymbol { SetMethod: { } setter } => compilation.IsSymbolAccessibleWithin(setter, compilation.Assembly),
					IFieldSymbol { IsReadOnly: false, IsConst: false } field => compilation.IsSymbolAccessibleWithin(field, compilation.Assembly),
					_ => false,
				};

				if (!settable || Render(argument.Value, compilation) is not { } rendered)
				{
					return null;
				}

				named.Add($"{Escape(argument.Key)} = {rendered}");
			}

			string creation = $"new {attributeClass.ToDisplayString(NameFormat)}({string.Join(", ", arguments)})";
			return named.Count == 0 ? creation : $"{creation} {{ {string.Join(", ", named)} }}";
		}

		private static string? Render(TypedConstant constant, Compilation compilation)
		{
			if (constant.Kind == TypedConstantKind.Error)
			{
				return null;
			}

			if (constant.IsNull)
			{
				// Typed, so that overload resolution picks the constructor the attribute was declared with.
				return constant.Type is { } nullType && Reachability.IsReachable(nullType, compilation)
					? $"default({nullType.ToDisplayString(NameFormat)})"
					: "null";
			}

			switch (constant.Kind)
			{
				case TypedConstantKind.Array:
					List<string> items = [];
					foreach (TypedConstant item in constant.Values)
					{
						if (Render(item, compilation) is not { } rendered)
						{
							return null;
						}

						items.Add(rendered);
					}

					return constant.Type is IArrayTypeSymbol array && Reachability.IsReachable(array.ElementType, compilation)
						? $"new {array.ElementType.ToDisplayString(NameFormat)}[] {{ {string.Join(", ", items)} }}"
						: null;

				case TypedConstantKind.Type:
					if (constant.Value is INamedTypeSymbol { IsUnboundGenericType: true } unbound)
					{
						// typeof(X<>), typeof(X<,>): the definition with empty type-argument slots.
						INamedTypeSymbol definition = unbound.OriginalDefinition;
						return Reachability.IsReachable(definition, compilation) && definition.ContainingType is not { IsGenericType: true }
							? $"typeof({definition.ToDisplayString(NameFormat.WithGenericsOptions(SymbolDisplayGenericsOptions.None))}<{new string(',', definition.Arity - 1)}>)"
							: null;
					}

					return constant.Value is ITypeSymbol type && Reachability.IsReachable(type, compilation)
						? $"typeof({type.ToDisplayString(NameFormat)})"
						: null;

				case TypedConstantKind.Enum:
					return constant.Type is INamedTypeSymbol enumType && Reachability.IsReachable(enumType, compilation) && constant.Value is { } enumValue
						? $"({enumType.ToDisplayString(NameFormat)})({Literal(enumValue)})"
						: null;

				default:
					return constant.Value is { } value ? Literal(value) : null;
			}
		}

		private static string Literal(object value) =>
			value switch
			{
				string text => SymbolDisplay.FormatLiteral(text, quote: true),
				char character => SymbolDisplay.FormatLiteral(character, quote: true),
				bool flag => flag ? "true" : "false",
				double number when double.IsNaN(number) => "global::System.Double.NaN",
				double number when double.IsPositiveInfinity(number) => "global::System.Double.PositiveInfinity",
				double number when double.IsNegativeInfinity(number) => "global::System.Double.NegativeInfinity",
				double number => "(" + number.ToString("R", CultureInfo.InvariantCulture) + "D)",
				float number when float.IsNaN(number) => "global::System.Single.NaN",
				float number when float.IsPositiveInfinity(number) => "global::System.Single.PositiveInfinity",
				float number when float.IsNegativeInfinity(number) => "global::System.Single.NegativeInfinity",
				float number => "(" + number.ToString("R", CultureInfo.InvariantCulture) + "F)",
				long number => "(" + number.ToString(CultureInfo.InvariantCulture) + "L)",
				ulong number => number.ToString(CultureInfo.InvariantCulture) + "UL",
				uint number => number.ToString(CultureInfo.InvariantCulture) + "U",
				sbyte number => "((sbyte)(" + number.ToString(CultureInfo.InvariantCulture) + "))",
				byte number => "((byte)(" + number.ToString(CultureInfo.InvariantCulture) + "))",
				short number => "((short)(" + number.ToString(CultureInfo.InvariantCulture) + "))",
				ushort number => "((ushort)(" + number.ToString(CultureInfo.InvariantCulture) + "))",
				int number => "(" + number.ToString(CultureInfo.InvariantCulture) + ")",
				_ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "null",
			};

		private static string Escape(string name) => Identifiers.Member(name);

		/// <summary>An attribute the generated code cannot rebuild: reported on the attribute when <paramref name="type"/>
		/// declares it, on <paramref name="type"/> when it is inherited (so each derived type is reported where it is).</summary>
		private static DiagnosticInfo Unbuildable(AttributeData attribute, INamedTypeSymbol type, string typeName, bool own) =>
			DiagnosticInfo.Create(
				UnbuildableAttribute,
				(own ? attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation() : null) ?? type.Locations.FirstOrDefault(),
				attribute.AttributeClass?.Name ?? "attribute",
				typeName);

		private static bool Derives(INamedTypeSymbol? type, INamedTypeSymbol? baseType)
		{
			for (INamedTypeSymbol? current = type; current is not null && baseType is not null; current = current.BaseType)
			{
				if (SymbolEqualityComparer.Default.Equals(current, baseType))
				{
					return true;
				}
			}

			return false;
		}

		private static bool HasTypeParameters(INamedTypeSymbol type)
		{
			for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
			{
				if (current.TypeParameters.Length > 0)
				{
					return true;
				}
			}

			return false;
		}

		private static bool IsAccessible(INamedTypeSymbol type, Compilation compilation) =>
			!Reachability.IsFileLocal(type) && compilation.IsSymbolAccessibleWithin(type, compilation.Assembly);

		private sealed record Known(
			INamedTypeSymbol ValidationAttribute,
			INamedTypeSymbol? ValidatableObject,
			INamedTypeSymbol? DisplayAttribute,
			INamedTypeSymbol? AttributeUsage);
	}
}
