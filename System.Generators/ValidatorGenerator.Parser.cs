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
using System.Threading;

using Microsoft.CodeAnalysis;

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
		// .NET 11 asynchronous validation: absent from an older framework, where no type can have an asynchronous rule.
		private const string AsyncValidationAttributeName = "System.ComponentModel.DataAnnotations.AsyncValidationAttribute";
		private const string AsyncValidatableObjectName = "System.ComponentModel.DataAnnotations.IAsyncValidatableObject";
		private const string DisplayAttributeName = "System.ComponentModel.DataAnnotations.DisplayAttribute";
		private const string ReplacesAttributeValidationName = "System.ComponentModel.DataAnnotations.ReplacesAttributeValidationAttribute";
		private const string RunsAfterFailedAttributesName = "System.ComponentModel.DataAnnotations.RunsAfterFailedAttributesAttribute";
		private const string JsonPropertyNameAttributeName = "System.Text.Json.Serialization.JsonPropertyNameAttribute";
		private const string ValidatorResolvedAtRuntimeName = "System.ComponentModel.DataAnnotations.ValidatorResolvedAtRuntimeAttribute";
		private const string AssemblyMetadataName = "System.Reflection.AssemblyMetadataAttribute";

		/// <summary>The key of the index entries (<c>[assembly: AssemblyMetadata]</c>) naming a type a validator of the
		/// assembly validates.</summary>
		internal const string ValidatedKey = "Xpandables.Validations.Validated";

		/// <summary>The key of the index entries naming a type with no rule and no validator in the assembly.</summary>
		internal const string UnvalidatedKey = "Xpandables.Validations.Unvalidated";

		/// <summary>
		/// The index of every referenced assembly that references the contracts: the types their validators validate,
		/// and their types with no rule and no validator (ordinal by assembly, then type). Validators are read from the
		/// index, not from the types: an internal validator is not in the metadata a reference exposes.
		/// </summary>
		public static (EquatableArray<string> Validated, EquatableArray<ImportedTypeModel> Unvalidated) Imported(
			Compilation compilation,
			CancellationToken cancellationToken)
		{
			string? contracts = compilation.GetTypeByMetadataName(RequiresValidationName)?.ContainingAssembly.Name;
			SortedSet<string> validated = new(StringComparer.Ordinal);
			List<ImportedTypeModel> unvalidated = [];

			foreach (IAssemblySymbol assembly in compilation.SourceModule.ReferencedAssemblySymbols)
			{
				cancellationToken.ThrowIfCancellationRequested();

				if (!assembly.Modules.Any(module => module.ReferencedAssemblies.Any(reference => reference.Name == contracts)))
				{
					continue;
				}

				foreach (AttributeData attribute in assembly.GetAttributes())
				{
					if (attribute.ConstructorArguments.Length != 2
						|| attribute.ConstructorArguments[0].Value is not string key
						|| attribute.ConstructorArguments[1].Value is not string type
						|| attribute.AttributeClass?.ToDisplayString() != AssemblyMetadataName)
					{
						continue;
					}

					if (key == ValidatedKey)
					{
						validated.Add(type);
					}
					else if (key == UnvalidatedKey)
					{
						unvalidated.Add(new ImportedTypeModel(type, assembly.Name));
					}
				}
			}

			return (
				validated.ToEquatableArray(),
				unvalidated
					.OrderBy(static type => type.Assembly, StringComparer.Ordinal)
					.ThenBy(static type => type.FullName, StringComparer.Ordinal)
					.ToEquatableArray());
		}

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

			if (!Pipeline.IsFirstCandidate(type, context.Node, Pipeline.IsClassWithBaseList, cancellationToken))
			{
				return null;
			}

			if (type.IsAbstract || type.IsStatic)
			{
				return null;
			}

			// A validator excluded from registration is registered by hand: it still validates its types, for XVA004.
			if (Usage.IsExcludedFromRegistration(type))
			{
				return Excluded(type, compilation);
			}

			Known known = new(
				validationAttribute,
				compilation.GetTypeByMetadataName(ValidatableObjectName),
				compilation.GetTypeByMetadataName(DisplayAttributeName),
				compilation.GetTypeByMetadataName(JsonPropertyNameAttributeName),
				compilation.GetTypeByMetadataName(AsyncValidationAttributeName),
				compilation.GetTypeByMetadataName(AsyncValidatableObjectName));

			ImmutableArray<DiagnosticInfo>.Builder diagnostics = ImmutableArray.CreateBuilder<DiagnosticInfo>();
			Location? location = type.Locations.FirstOrDefault();
			string name = type.ToDisplayString();
			bool generic = HasTypeParameters(type);
			bool accessible = Reachability.IsReachable(type, compilation);

			// CS0619, which no pragma suppresses: the generated code cannot name the type.
			string? notRegistered = !accessible ? InaccessibleReason
				: Usage.IsErrorObsolete(type) ? "it is [Obsolete] as an error, which generated code cannot reference"
				: null;

			ValidatedTypeModel? validated = null;
			UnvalidatedModel? unvalidated = null;
			UnbuildableModel? unbuildable = null;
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
					int before = diagnostics.Count;
					validated = Validated(type, compilation, known, diagnostics, cancellationToken);

					// The diagnostics of a rule that cannot be rebuilt (XVA003) are reported by the registration step: a
					// validator marked [ReplacesAttributeValidation] makes them moot. With none, a type without a validated
					// model has no rule at all: reported (XVA004) by the application unless a validator validates it, or
					// marked as validated by a validator a custom provider supplies at run time.
					if (diagnostics.Count > before)
					{
						unbuildable = new UnbuildableModel(type.ToDisplayString(NameFormat), diagnostics.Skip(before).ToEquatableArray());
						diagnostics.RemoveRange(before, diagnostics.Count - before);
					}
					else if (validated is null
						&& !type.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == ValidatorResolvedAtRuntimeName))
					{
						unvalidated = new UnvalidatedModel(
							type.ToDisplayString(NameFormat),
							DiagnosticInfo.Create(NoValidator, location, name, Pipeline.AssemblyName(compilation)));
					}
				}
			}

			ImmutableArray<ValidatorClassModel>.Builder validators = ImmutableArray.CreateBuilder<ValidatorClassModel>();
			if (compilation.GetTypeByMetadataName(ValidatorName) is { } validatorContract)
			{
				INamedTypeSymbol? compositeContract = compilation.GetTypeByMetadataName(CompositeValidatorName);
				INamedTypeSymbol[] contracts = Contracts(type, validatorContract);

				bool composite = compositeContract is not null
					&& type.AllInterfaces.Any(contract => SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, compositeContract));

				if (contracts.Length > 0 && !composite)
				{
					if (generic)
					{
						// XVA002 advises registering its closed forms by hand: the types it validates count for XVA004.
						diagnostics.Add(DiagnosticInfo.Create(GenericNotRegistered, location, name));
						validators.AddRange(Hand(type, contracts));
					}
					else if (notRegistered is not null)
					{
						diagnostics.Add(DiagnosticInfo.Create(NotRegistered, location, name, notRegistered));
					}
					else if (contracts.Any(contract =>
						!Reachability.IsReachable(contract.TypeArguments[0], compilation) || Usage.IsErrorObsolete(contract.TypeArguments[0])))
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
						bool replaces = Marked(type, ReplacesAttributeValidationName);
						bool runsAfter = Marked(type, RunsAfterFailedAttributesName);
						foreach (INamedTypeSymbol contract in contracts)
						{
							validators.Add(new ValidatorClassModel(
								contract.TypeArguments[0].ToDisplayString(NameFormat),
								implementation,
								Usage.SuppressedIds(type).Items.Concat(Usage.SuppressedIds(contract.TypeArguments[0]).Items).ToEquatableArray(),
								replaces,
								Registered: true,
								RunsAfterFailedAttributes: runsAfter));
						}
					}
				}
			}

			return validated is null && unvalidated is null && unbuildable is null && validators.Count == 0 && diagnostics.Count == 0
				? null
				: new TypeModel(validated, validators.ToEquatableArray(), diagnostics.ToEquatableArray(), unvalidated, unbuildable);
		}

		/// <summary>Whether <paramref name="type"/> or a base class carries the attribute <paramref name="attributeName"/>
		/// (both marks of a validator are inherited).</summary>
		private static bool Marked(INamedTypeSymbol type, string attributeName)
		{
			for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
			{
				if (current.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == attributeName))
				{
					return true;
				}
			}

			return false;
		}

		/// <summary>A validator excluded from registration is registered by hand: it is not checked for what generated code
		/// needs, and only tells which types a validator validates (XVA004).</summary>
		private static TypeModel? Excluded(INamedTypeSymbol type, Compilation compilation)
		{
			if (compilation.GetTypeByMetadataName(ValidatorName) is not { } validatorContract)
			{
				return null;
			}

			// A composite is left out like on the main path: it does not validate a type by itself.
			if (compilation.GetTypeByMetadataName(CompositeValidatorName) is { } compositeContract
				&& type.AllInterfaces.Any(contract => SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, compositeContract)))
			{
				return null;
			}

			ValidatorClassModel[] validators = [.. Hand(type, Contracts(type, validatorContract))];

			return validators.Length == 0
				? null
				: new TypeModel(null, validators.ToEquatableArray(), default, null, null);
		}

		/// <summary>The closed <c>IValidator&lt;T&gt;</c> contracts of <paramref name="type"/>.</summary>
		private static INamedTypeSymbol[] Contracts(INamedTypeSymbol type, INamedTypeSymbol validatorContract) =>
			[.. type.AllInterfaces.Where(contract =>
				SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, validatorContract)
				&& contract.TypeArguments[0] is not ITypeParameterSymbol)];

		/// <summary>The models of a validator registered by hand, not by generated code: they only tell which types it validates.</summary>
		private static IEnumerable<ValidatorClassModel> Hand(INamedTypeSymbol type, INamedTypeSymbol[] contracts)
		{
			string implementation = type.ToDisplayString(NameFormat);
			bool replaces = Marked(type, ReplacesAttributeValidationName);
			return contracts.Select(contract => new ValidatorClassModel(
				contract.TypeArguments[0].ToDisplayString(NameFormat),
				implementation,
				default,
				ReplacesAttributes: replaces,
				Registered: false,
				RunsAfterFailedAttributes: false));
		}

		private const string InaccessibleReason = "it is not accessible from generated code; make it internal or public";

		/// <summary>Whether <paramref name="type"/> declares DataAnnotations rules (cheaply: for a diagnostic only).</summary>
		private static bool HasRules(INamedTypeSymbol type, Known known)
		{
			if ((known.ValidatableObject is not null && type.AllInterfaces.Contains(known.ValidatableObject, SymbolEqualityComparer.Default))
				|| TypeAttributes(type).Any(attribute => Symbols.DerivesFrom(attribute.AttributeClass, known.ValidationAttribute)))
			{
				return true;
			}

			// Inherited properties too: a type whose rules all come from its base is validated by them.
			for (INamedTypeSymbol? current = type; current is not null && current.SpecialType != SpecialType.System_Object; current = current.BaseType)
			{
				if (current.GetMembers().OfType<IPropertySymbol>().Any(property =>
					PropertyAttributes(property).Any(attribute => Symbols.DerivesFrom(attribute.AttributeClass, known.ValidationAttribute))))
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
			List<JsonNameModel> jsonNames = [];
			bool asynchronous = false;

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

					List<AttributeData> attributes = PropertyAttributes(property);
					if (JsonName(attributes, known) is { } jsonName)
					{
						jsonNames.Add(new JsonNameModel(property.Name, jsonName));
					}

					bool own = SymbolEqualityComparer.Default.Equals(current, type);
					List<string> rules = [];
					foreach (AttributeData attribute in attributes.Where(attribute => Symbols.DerivesFrom(attribute.AttributeClass, known.ValidationAttribute)))
					{
						if (TypedConstants.Construction(attribute, compilation) is { } creation)
						{
							rules.Add(creation);
							asynchronous |= IsAsync(attribute, known);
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

			List<AttributeData> typeAttributes = TypeAttributes(type);
			List<string> typeRules = [];
			foreach (AttributeData attribute in typeAttributes.Where(attribute => Symbols.DerivesFrom(attribute.AttributeClass, known.ValidationAttribute)))
			{
				if (TypedConstants.Construction(attribute, compilation) is { } creation)
				{
					typeRules.Add(creation);
					asynchronous |= IsAsync(attribute, known);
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
			bool asyncValidatable = known.AsyncValidatableObject is not null
				&& type.AllInterfaces.Contains(known.AsyncValidatableObject, SymbolEqualityComparer.Default);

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
				asyncValidatable,
				asynchronous,
				Usage.SuppressedIds(type),
				jsonNames.ToEquatableArray());
		}

		/// <summary>Whether <paramref name="attribute"/> is an <c>AsyncValidationAttribute</c> (.NET 11).</summary>
		private static bool IsAsync(AttributeData attribute, Known known) =>
			known.AsyncValidationAttribute is not null && Symbols.DerivesFrom(attribute.AttributeClass, known.AsyncValidationAttribute);

		/// <summary>The JSON name of a property's <c>[JsonPropertyName]</c>, if it has one.</summary>
		private static string? JsonName(List<AttributeData> attributes, Known known)
		{
			AttributeData? attribute = known.JsonPropertyNameAttribute is null
				? null
				: attributes.FirstOrDefault(attribute => SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, known.JsonPropertyNameAttribute));

			return attribute is { ConstructorArguments.Length: 1 } && attribute.ConstructorArguments[0].Value is string { Length: > 0 } name
				? name
				: null;
		}

		/// <summary>A property's attributes, with those its overridden declarations pass on (inheritable, and only when
		/// the class allows several or the derived declaration does not repeat it).</summary>
		private static List<AttributeData> PropertyAttributes(IPropertySymbol property)
		{
			List<AttributeData> attributes = [.. property.GetAttributes()];

			for (IPropertySymbol? overridden = property.OverriddenProperty; overridden is not null; overridden = overridden.OverriddenProperty)
			{
				AddInherited(attributes, overridden.GetAttributes());
			}

			return attributes;
		}

		/// <summary>A type's attributes, with those its base types pass on.</summary>
		private static List<AttributeData> TypeAttributes(INamedTypeSymbol type)
		{
			List<AttributeData> attributes = [.. type.GetAttributes()];

			for (INamedTypeSymbol? current = type.BaseType; current is not null && current.SpecialType != SpecialType.System_Object; current = current.BaseType)
			{
				AddInherited(attributes, current.GetAttributes());
			}

			return attributes;
		}

		private static void AddInherited(List<AttributeData> attributes, ImmutableArray<AttributeData> inherited)
		{
			foreach (AttributeData attribute in inherited)
			{
				(bool isInherited, bool allowMultiple) = Symbols.AttributeUsage(attribute.AttributeClass);
				if (isInherited
					&& (allowMultiple || !attributes.Any(existing => SymbolEqualityComparer.Default.Equals(existing.AttributeClass, attribute.AttributeClass))))
				{
					attributes.Add(attribute);
				}
			}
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
			if (attributes.FirstOrDefault(attribute => Symbols.DerivesFrom(attribute.AttributeClass, known.DisplayAttribute)) is not { } display)
			{
				return null;
			}

			if (TypedConstants.Construction(display, compilation) is { } creation)
			{
				return new DisplayModel(creation);
			}

			rebuilt = false;
			diagnostics.Add(Unbuildable(display, type, typeName, own));
			return null;
		}

		/// <summary>An attribute the generated code cannot rebuild: reported on the attribute when <paramref name="type"/>
		/// declares it, on <paramref name="type"/> when it is inherited (so each derived type is reported where it is).</summary>
		private static DiagnosticInfo Unbuildable(AttributeData attribute, INamedTypeSymbol type, string typeName, bool own) =>
			DiagnosticInfo.Create(
				UnbuildableAttribute,
				(own ? attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation() : null) ?? type.Locations.FirstOrDefault(),
				attribute.AttributeClass?.Name ?? "attribute",
				typeName);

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

		private sealed record Known(
			INamedTypeSymbol ValidationAttribute,
			INamedTypeSymbol? ValidatableObject,
			INamedTypeSymbol? DisplayAttribute,
			INamedTypeSymbol? JsonPropertyNameAttribute,
			INamedTypeSymbol? AsyncValidationAttribute,
			INamedTypeSymbol? AsyncValidatableObject);
	}
}
