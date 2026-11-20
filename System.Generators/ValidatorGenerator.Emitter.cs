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
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace System.ComponentModel.DataAnnotations;

public sealed partial class ValidatorGenerator
{
	/// <summary>Writes the generated validators.</summary>
	private static class Emitter
	{
		private const string DataAnnotations = "global::System.ComponentModel.DataAnnotations";
		private const string Helper = DataAnnotations + ".GeneratedValidation";
		private const string DisplayAttribute = DataAnnotations + ".DisplayAttribute";
		private const string Results = "global::System.Collections.Generic.IReadOnlyCollection<" + DataAnnotations + ".ValidationResult>";

		private const string ServiceCollection = "global::Microsoft.Extensions.DependencyInjection.IServiceCollection";
		private const string Extensions = "global::Microsoft.Extensions.DependencyInjection.ValidatorServiceCollectionExtensions";

		internal static string MetadataName(string assemblyName) =>
			"Microsoft.Extensions.DependencyInjection." + Identifiers.Assembly(assemblyName) + "ValidatorRegistrations";

		public static void EmitRegistration(SourceProductionContext context, ImmutableArray<TypeModel> types, CompilationModel compilation)
		{
			if (!compilation.HasContracts)
			{
				return;
			}

			EmitRunsAfterFailure(context, types);

			// A type whose validator replaces the attribute rules keeps that validator only.
			HashSet<string> replaced = [.. types.SelectMany(static type => type.Validators.Items)
				.Where(static validator => validator.ReplacesAttributes)
				.Select(static validator => validator.Argument)];

			HashSet<string> validatedByAValidator = new(
				types.SelectMany(static type => type.Validators.Items).Select(static validator => validator.Argument),
				StringComparer.Ordinal);

			EmitIndex(context, compilation.AssemblyName, validatedByAValidator, types);

			// XVA004 is checked by an application that validates: one that declares a validator, references a project that
			// does, or references the endpoint validation. A library cannot see the projects that reference it, where the
			// validator of one of its types may live; a client that only sends the shared requests never validates them.
			// The MSBuild property forces the check either way.
			bool check = compilation.ForcedCheck
				?? (compilation.IsExecutable
					&& (validatedByAValidator.Count > 0 || compilation.ValidatedElsewhere.Length > 0 || compilation.ReferencesEndpointValidation));

			validatedByAValidator.UnionWith(compilation.ValidatedElsewhere.Items);
			foreach (TypeModel type in types)
			{
				if (type.Unbuildable is { } unbuildable && !replaced.Contains(unbuildable.FullName))
				{
					foreach (DiagnosticInfo diagnostic in unbuildable.Diagnostics)
					{
						context.ReportDiagnostic(diagnostic.ToDiagnostic());
					}
				}

				if (check && type.Unvalidated is { } unvalidated && !validatedByAValidator.Contains(unvalidated.FullName))
				{
					context.ReportDiagnostic(unvalidated.Diagnostic.ToDiagnostic());
				}
			}

			foreach (ImportedTypeModel imported in compilation.UnvalidatedElsewhere)
			{
				if (check && validatedByAValidator.Add(imported.FullName))
				{
					context.ReportDiagnostic(Diagnostic.Create(
						NoValidator,
						Location.None,
						imported.FullName.StartsWith(Global, StringComparison.Ordinal) ? imported.FullName.Substring(Global.Length) : imported.FullName,
						imported.Assembly));
				}
			}

			string[] registrations = [.. types
				.SelectMany(type => type.Validators.Items
					.Concat(type.Validated is { } validated && !replaced.Contains(validated.FullName)
						? [new ValidatorClassModel(validated.FullName, $"global::System.ComponentModel.DataAnnotations.Generated.{validated.ClassName}", validated.SuppressedIds, false, true, false)]
						: []))
				.Where(static validator => validator.Registered)
				// A replacing validator removes the attribute validator another project registers for its type, in any order.
				.Select(validator => $"{Extensions}.{(validator.ReplacesAttributes ? "AddXReplacingValidator" : "AddXValidator")}<{validator.Argument}, {validator.Implementation}>(services);")
				.Distinct()
				.OrderBy(line => line, StringComparer.Ordinal)];

			if (registrations.Length == 0 && !compilation.IsExecutable)
			{
				return;
			}

			GeneratedNames.Report(context, MetadataName(compilation.AssemblyName), compilation.Colliding);

			string name = Identifiers.Assembly(compilation.AssemblyName);
			StringBuilder source = new();
			// An [Obsolete] (warning form) or [Experimental] validator or validated type: the ids its references raise.
			source.Append(GeneratedText.Header(
				types.SelectMany(static type => type.Validators.Items.SelectMany(static validator => validator.SuppressedIds.Items)
					.Concat(type.Validated?.SuppressedIds.Items ?? []))));
			source.AppendLine();
			source.AppendLine("namespace Microsoft.Extensions.DependencyInjection;");
			source.AppendLine();
			source.AppendLine("/// <summary>Registers the validators of the assembly, and the generated attribute validators, with closed types.</summary>");
			source.AppendLine(GeneratedText.GeneratedCodeAttribute);
			source.AppendLine($"public static class {name}ValidatorRegistrations");
			source.AppendLine("{");
			source.AppendLine("\t/// <summary>Registers every validator of the assembly (TryAddEnumerable: calling it twice registers nothing more).</summary>");
			source.AppendLine("\t/// <param name=\"services\">The service collection.</param>");
			source.AppendLine("\t/// <returns>The service collection.</returns>");
			source.AppendLine($"\tpublic static {ServiceCollection} AddX{name}Validators(this {ServiceCollection} services)");
			source.AppendLine("\t{");
			source.AppendLine("\t\tglobal::System.ArgumentNullException.ThrowIfNull(services);");
			source.AppendLine();
			foreach (string registration in registrations)
			{
				source.AppendLine($"\t\t{registration}");
			}

			source.AppendLine("\t\treturn services;");
			source.AppendLine("\t}");
			source.AppendLine("}");

			context.AddSource($"{name}.ValidatorRegistrations.g.cs", SourceText.From(GeneratedText.Crlf(source.ToString()), Encoding.UTF8));
		}

		private const string Global = "global::";

		/// <summary>
		/// The index the application reads for XVA004 (<c>[assembly: AssemblyMetadata]</c>, kept in reference assemblies):
		/// the types a validator of this assembly validates, internal ones included, and the types with no rule and no
		/// validator here.
		/// </summary>
		private static void EmitIndex(
			SourceProductionContext context,
			string assemblyName,
			HashSet<string> validatedByAValidator,
			ImmutableArray<TypeModel> types)
		{
			string[] entries = [.. validatedByAValidator
				.OrderBy(static type => type, StringComparer.Ordinal)
				.Select(static type => Entry(Parser.ValidatedKey, type))
				.Concat(types
					.Select(static type => type.Unvalidated?.FullName)
					.OfType<string>()
					.Where(type => !validatedByAValidator.Contains(type))
					.Distinct(StringComparer.Ordinal)
					.OrderBy(static type => type, StringComparer.Ordinal)
					.Select(static type => Entry(Parser.UnvalidatedKey, type)))];

			if (entries.Length == 0)
			{
				return;
			}

			StringBuilder source = new();
			source.Append(GeneratedText.Header([]));
			source.AppendLine();
			foreach (string entry in entries)
			{
				source.AppendLine(entry);
			}

			context.AddSource(
				$"{Identifiers.Assembly(assemblyName)}.ValidatorIndex.g.cs",
				SourceText.From(GeneratedText.Crlf(source.ToString()), Encoding.UTF8));

			static string Entry(string key, string type) =>
				$"[assembly: global::System.Reflection.AssemblyMetadata({SymbolDisplay.FormatLiteral(key, quote: true)}, {SymbolDisplay.FormatLiteral(type, quote: true)})]";
		}

		public static void EmitValidator(SourceProductionContext context, TypeModel type)
		{
			foreach (DiagnosticInfo diagnostic in type.Diagnostics)
			{
				context.ReportDiagnostic(diagnostic.ToDiagnostic());
			}

			if (type.Validated is not { } validated)
			{
				return;
			}

			context.AddSource($"{validated.ClassName}.AttributeValidator.g.cs", SourceText.From(GeneratedText.Crlf(Write(validated)), Encoding.UTF8));
		}

		/// <summary>The second part of each generated attribute validator whose type has validators marked
		/// <c>[RunsAfterFailedAttributes]</c> among those <c>AddX{Assembly}Validators()</c> registers: the mark, as type tests.</summary>
		private static void EmitRunsAfterFailure(SourceProductionContext context, ImmutableArray<TypeModel> types)
		{
			ILookup<string, ValidatorClassModel> marked = types
				.SelectMany(static type => type.Validators.Items)
				.Where(static validator => validator.RunsAfterFailedAttributes && validator.Registered)
				.ToLookup(static validator => validator.Argument, StringComparer.Ordinal);

			foreach (ValidatedTypeModel validated in types.Select(static type => type.Validated).OfType<ValidatedTypeModel>())
			{
				ValidatorClassModel[] validators = [.. marked[validated.FullName]];
				if (validators.Length == 0)
				{
					continue;
				}

				string[] implementations = [.. validators
					.Select(static validator => validator.Implementation)
					.Distinct(StringComparer.Ordinal)
					.OrderBy(static implementation => implementation, StringComparer.Ordinal)];

				StringBuilder source = new();
				source.Append(GeneratedText.Header(validators
					.SelectMany(static validator => validator.SuppressedIds.Items)
					.Concat(validated.SuppressedIds.Items)));
				source.AppendLine();
				source.AppendLine("namespace System.ComponentModel.DataAnnotations.Generated;");
				source.AppendLine();
				source.AppendLine($"internal sealed partial class {validated.ClassName}");
				source.AppendLine("{");
				source.AppendLine("\t/// <inheritdoc/>");
				source.AppendLine($"\tprotected override bool RunsAfterFailure({DataAnnotations}.IValidator<{validated.FullName}> validator) =>");
				source.AppendLine($"\t\t{string.Join(" || ", implementations.Select(static implementation => $"validator is {implementation}"))};");
				source.AppendLine("}");

				context.AddSource($"{validated.ClassName}.RunsAfterFailure.g.cs", SourceText.From(GeneratedText.Crlf(source.ToString()), Encoding.UTF8));
			}
		}

		private static string Write(ValidatedTypeModel type)
		{
			StringBuilder source = new();
			source.AppendLine("// <auto-generated/>");
			source.AppendLine("#nullable disable");
			// An attribute constructor the user marked [Obsolete] (warning form) is called here too: the warning was
			// theirs to suppress at the attribute, and generated code cannot be. The type itself may be [Obsolete] or
			// [Experimental]: the ids its references raise.
			source.Append(Usage.Pragma(type.SuppressedIds.Items.Concat(["CS0612", "CS0618"]), "\r\n"));
			source.AppendLine();
			source.AppendLine("namespace System.ComponentModel.DataAnnotations.Generated;");
			source.AppendLine();
			source.AppendLine($"/// <summary>Validates <see cref=\"{type.FullName}\"/> as Validator.TryValidateObject(…, validateAllProperties: true) does, without reflection.</summary>");
			source.AppendLine(GeneratedText.GeneratedCodeAttribute);
			source.AppendLine($"internal sealed partial class {type.ClassName}(global::System.IServiceProvider services) : {DataAnnotations}.AttributeValidator<{type.FullName}>");
			source.AppendLine("{");

			for (int index = 0; index < type.Properties.Length; index++)
			{
				PropertyModel property = type.Properties[index];
				source.AppendLine($"\tprivate static readonly {DataAnnotations}.ValidationAttribute[] s_p{index} = [{string.Join(", ", property.Attributes.Items)}];");
				if (property.Display is { } display)
				{
					source.AppendLine($"\tprivate static readonly {DisplayAttribute} s_display_p{index} = {display.Creation};");
				}
			}

			if (type.TypeAttributes.Length > 0)
			{
				source.AppendLine($"\tprivate static readonly {DataAnnotations}.ValidationAttribute[] s_type = [{string.Join(", ", type.TypeAttributes.Items)}];");
			}

			if (type.Display is { } typeDisplay)
			{
				source.AppendLine($"\tprivate static readonly {DisplayAttribute} s_display_type = {typeDisplay.Creation};");
			}

			bool renames = type.JsonNames.Length > 0;
			if (renames)
			{
				source.AppendLine();
				source.AppendLine("\t// The JSON path of each member named otherwise in JSON: no naming policy converts it again.");
				source.AppendLine("\tprivate static string MemberName(string member) => member switch");
				source.AppendLine("\t{");
				foreach (JsonNameModel jsonName in type.JsonNames)
				{
					source.AppendLine($"\t\t{SymbolDisplay.FormatLiteral(jsonName.Property, quote: true)} => {SymbolDisplay.FormatLiteral("$." + jsonName.JsonName, quote: true)},");
				}

				source.AppendLine("\t\t_ => member,");
				source.AppendLine("\t};");
			}

			string typeName = SymbolDisplay.FormatLiteral(type.TypeName, quote: true);
			string typeDisplayName = type.Display is null ? typeName : $"s_display_type.GetName() ?? {typeName}";

			source.AppendLine();
			source.AppendLine("\t/// <inheritdoc/>");
			source.AppendLine($"\tpublic override {Results} Validate({type.FullName} instance)");
			source.AppendLine("\t{");
			source.AppendLine("\t\tglobal::System.ArgumentNullException.ThrowIfNull(instance);");
			source.AppendLine($"\t\tglobal::System.Collections.Generic.ICollection<{DataAnnotations}.ValidationResult> errors = null;");

			for (int index = 0; index < type.Properties.Length; index++)
			{
				PropertyModel property = type.Properties[index];
				string name = SymbolDisplay.FormatLiteral(property.Name, quote: true);
				string displayName = property.Display is not null ? $"s_display_p{index}.GetName() ?? {name}" : name;
				string access = Identifiers.Member(property.Name);
				source.AppendLine($"\t\t{Helper}.Validate(instance.{access}, {Helper}.CreateContext(instance, {displayName}, {name}, services), s_p{index}, ref errors);");
			}

			if (type.TypeAttributes.Length > 0)
			{
				ReturnIfErrors(source, renames);
				source.AppendLine($"\t\t{Helper}.Validate(instance, {Helper}.CreateContext(instance, {typeDisplayName}, null, services), s_type, ref errors);");
			}

			if (type.IsValidatableObject)
			{
				ReturnIfErrors(source, renames);
				source.AppendLine($"\t\t{Helper}.ValidateObject(instance, {Helper}.CreateContext(instance, {typeDisplayName}, null, services), ref errors);");
			}

			source.AppendLine();
			source.AppendLine($"\t\treturn {Returned(renames)};");
			source.AppendLine("\t}");

			if (type.HasAsyncAttributes || type.IsAsyncValidatableObject)
			{
				WriteAsync(source, type, typeDisplayName, renames);
			}

			source.AppendLine("}");
			return source.ToString();
		}

		/// <summary>The asynchronous form, for a type with an asynchronous rule (.NET 11): the same steps as
		/// <c>Validate</c>, through the helper's asynchronous ones, and <c>IAsyncValidatableObject.ValidateAsync</c> in
		/// place of <c>IValidatableObject.Validate</c>, as .NET's asynchronous validation does.</summary>
		private static void WriteAsync(StringBuilder source, ValidatedTypeModel type, string typeDisplayName, bool renames)
		{
			const string Token = "global::System.Threading.CancellationToken";

			source.AppendLine();
			source.AppendLine("\t/// <inheritdoc/>");
			source.AppendLine($"\tpublic override async global::System.Threading.Tasks.ValueTask<{Results}> ValidateAsync({type.FullName} instance, {Token} cancellationToken = default)");
			source.AppendLine("\t{");
			source.AppendLine("\t\tglobal::System.ArgumentNullException.ThrowIfNull(instance);");
			source.AppendLine($"\t\tglobal::System.Collections.Generic.ICollection<{DataAnnotations}.ValidationResult> errors = null;");

			for (int index = 0; index < type.Properties.Length; index++)
			{
				PropertyModel property = type.Properties[index];
				string name = SymbolDisplay.FormatLiteral(property.Name, quote: true);
				string displayName = property.Display is not null ? $"s_display_p{index}.GetName() ?? {name}" : name;
				string access = Identifiers.Member(property.Name);
				source.AppendLine($"\t\terrors = await {Helper}.ValidateAsync(instance.{access}, {Helper}.CreateContext(instance, {displayName}, {name}, services), s_p{index}, errors, cancellationToken).ConfigureAwait(false);");
			}

			if (type.TypeAttributes.Length > 0)
			{
				ReturnIfErrors(source, renames);
				source.AppendLine($"\t\terrors = await {Helper}.ValidateAsync(instance, {Helper}.CreateContext(instance, {typeDisplayName}, null, services), s_type, errors, cancellationToken).ConfigureAwait(false);");
			}

			if (type.IsAsyncValidatableObject)
			{
				ReturnIfErrors(source, renames);
				source.AppendLine($"\t\terrors = await {Helper}.ValidateObjectAsync(instance, {Helper}.CreateContext(instance, {typeDisplayName}, null, services), errors, cancellationToken).ConfigureAwait(false);");
			}
			else if (type.IsValidatableObject)
			{
				ReturnIfErrors(source, renames);
				source.AppendLine($"\t\t{Helper}.ValidateObject(instance, {Helper}.CreateContext(instance, {typeDisplayName}, null, services), ref errors);");
			}

			source.AppendLine();
			source.AppendLine($"\t\treturn {Returned(renames)};");
			source.AppendLine("\t}");
		}

		private static void ReturnIfErrors(StringBuilder source, bool renames)
		{
			source.AppendLine();
			source.AppendLine("\t\tif (errors is not null)");
			source.AppendLine("\t\t{");
			source.AppendLine($"\t\t\treturn {Returned(renames)};");
			source.AppendLine("\t\t}");
			source.AppendLine();
		}

		// The errors, renamed when the type has members named otherwise in JSON.
		private static string Returned(bool renames) =>
			renames ? $"{Helper}.Rename(errors, MemberName)" : $"({Results})errors ?? global::System.Array.Empty<{DataAnnotations}.ValidationResult>()";
	}
}
