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
using System.Globalization;
using System.Security;
using System.Text;

using Microsoft.CodeAnalysis.CSharp;

namespace System.Data;

public sealed partial class DataRecordGenerator
{
	/// <summary>Writes the metadata class of a record and the registration of an assembly's records.</summary>
	private static class Emitter
	{
		private const string UnsafeAccessor = "[global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.";

		public static string EmitRecord(RecordModel record)
		{
			string type = record.FullyQualifiedName;
			string className = record.SafeName + "DataRecordMetadata";
			var sb = new StringBuilder();

			// Obsolete members, and the ids a warning-form [Obsolete] or an [Experimental] type raises here, where the user
			// cannot suppress them.
			sb.Append(GeneratedText.Header(["CS0612", "CS0618", .. record.SuppressedIds.Items]));
			sb.AppendLine();
			sb.AppendLine("namespace System.Data.Generated");
			sb.AppendLine("{");
			sb.Append("    /// <summary>The data record metadata of <c>").Append(SecurityElement.Escape(type.Replace("global::", string.Empty))).AppendLine("</c>.</summary>");
			sb.Append("    internal sealed class ").Append(className).Append(" : global::System.Data.DataRecordMetadata<").Append(type).AppendLine(">");
			sb.AppendLine("    {");

			EmitConstructor(sb, record, className);
			EmitRead(sb, record);
			EmitGetValue(sb, record);
			EmitIncrementVersion(sb, record);
			EmitSetValue(sb, record);
			EmitAccessors(sb, record);

			sb.AppendLine("    }");
			sb.AppendLine("}");
			return sb.ToString();
		}

		public static string EmitRegistrations(IReadOnlyList<RecordModel> records, string assemblyName)
		{
			var sb = new StringBuilder();
			sb.Append(GeneratedText.Header(records.SelectMany(static record => record.SuppressedIds.Items)));
			sb.AppendLine();
			sb.AppendLine("namespace System.Data.Generated");
			sb.AppendLine("{");
			sb.AppendLine("    /// <summary>Registers the data records declared in this assembly.</summary>");
			sb.Append("    internal static class ").Append(Identifiers.Safe(assemblyName)).AppendLine("DataRecordRegistrations");
			sb.AppendLine("    {");
			sb.AppendLine("        [global::System.Runtime.CompilerServices.ModuleInitializer]");
			sb.AppendLine("        internal static void Register()");
			sb.AppendLine("        {");

			// Data values declared by a referenced assembly for a type of another: registered here, where they are used.
			var values = new HashSet<string>(StringComparer.Ordinal);
			foreach (RecordModel record in records)
			{
				foreach (ColumnModel column in record.Columns)
				{
					if (column.Value is { RegisterHere: true } value && values.Add(value.ValueTypeName))
					{
						sb.Append("            global::System.Data.DataValues.Register<").Append(value.ValueTypeName).Append(", ").Append(value.PrimitiveTypeName)
							.Append(">(static value => value.").Append(Identifiers.Member(value.ValueProperty))
							.Append(", static primitive => ").Append(string.Format(CultureInfo.InvariantCulture, value.WrapFormat, "primitive"))
							.Append(", ").Append(Literal(value.ValueProperty)).AppendLine(");");
					}
				}
			}

			foreach (RecordModel record in records)
			{
				sb.Append("            global::System.Data.DataRecords.Register(new global::System.Data.Generated.").Append(record.SafeName).AppendLine("DataRecordMetadata());");
			}

			sb.AppendLine("        }");
			sb.AppendLine("    }");
			sb.AppendLine("}");
			return sb.ToString();
		}

		private static void EmitConstructor(StringBuilder sb, RecordModel record, string className)
		{
			sb.Append("        public ").Append(className).AppendLine("()");
			sb.AppendLine("            : base(");
			sb.Append("                ").Append(Literal(record.Table)).AppendLine(",");
			sb.Append("                ").Append(record.Schema is null ? "null" : Literal(record.Schema)).AppendLine(",");

			sb.AppendLine("                new global::System.Data.DataColumnMetadata[]");
			sb.AppendLine("                {");
			foreach (ColumnModel column in record.Columns)
			{
				sb.Append("                    new(")
					.Append(Literal(column.PropertyName)).Append(", ")
					.Append(Literal(column.ColumnName)).Append(", ")
					.Append("typeof(").Append(column.ColumnTypeName).Append("), ")
					.Append(column.SqlTypeName is null ? "null" : Literal(column.SqlTypeName)).Append(", ")
					.Append(Bool(column.IsNullable)).Append(", ")
					.Append(Bool(column.IsKey)).Append(", ")
					.Append("global::System.Data.DataColumnGeneration.").Append(column.Generation).Append(", ")
					.Append(Bool(column.IsConcurrencyToken)).Append(", ")
					.Append(Bool(column.Setter != SetterKind.None))
					.Append(column.Value is null ? string.Empty : $", typeof({column.Value.ValueTypeName})")
					.Append(column.IsUnicode ? string.Empty : ", IsUnicode: false").AppendLine("),");
			}

			sb.AppendLine("                },");
			sb.AppendLine("                new global::System.Data.DataConstructorMetadata[]");
			sb.AppendLine("                {");
			foreach (ConstructorModel constructor in record.Constructors)
			{
				sb.Append("                    new(new string[] { ")
					.Append(string.Join(", ", constructor.Parameters.Items.Select(static p => Literal(p.Name))))
					.Append(" }, new int[] { ")
					.Append(string.Join(", ", constructor.Parameters.Items.Select(static p => p.Column.ToString(CultureInfo.InvariantCulture))))
					.AppendLine(" }),");
			}

			sb.AppendLine("                },");
			sb.Append("                ").Append(Bool(record.HasParameterlessConstructor)).AppendLine(")");
			sb.AppendLine("        {");
			sb.AppendLine("        }");
			sb.AppendLine();
		}

		private static void EmitRead(StringBuilder sb, RecordModel record)
		{
			string type = record.FullyQualifiedName;
			string reference = record.IsValueType ? "ref record" : "record";

			sb.Append("        public override ").Append(type).AppendLine(" Read(global::System.Data.Common.DbDataReader reader, global::System.Data.DataRecordPlan plan)");
			sb.AppendLine("        {");
			sb.AppendLine("            global::System.ArgumentNullException.ThrowIfNull(plan);");
			if (record.Constructors.Length > 0)
			{
				sb.AppendLine("            global::System.ReadOnlySpan<int> a = plan.ArgumentOrdinals;");
			}

			sb.Append("            ").Append(type).AppendLine(" record;");
			sb.AppendLine("            switch (plan.Constructor)");
			sb.AppendLine("            {");
			for (int c = 0; c < record.Constructors.Length; c++)
			{
				ConstructorModel constructor = record.Constructors[c];
				string arguments = string.Join(", ", constructor.Parameters.Items.Select(static (p, i) => Argument(p, i.ToString(CultureInfo.InvariantCulture))));
				sb.Append("                case ").Append(c.ToString(CultureInfo.InvariantCulture)).AppendLine(":");
				sb.Append("                    record = ")
					.Append(constructor.IsUnsafe ? $"__New{c.ToString(CultureInfo.InvariantCulture)}(" : $"new {type}(")
					.Append(arguments).AppendLine(");");
				sb.AppendLine("                    break;");
			}

			sb.AppendLine("                default:");
			if (record.HasParameterlessConstructor)
			{
				sb.Append("                    record = ").Append(record.ParameterlessIsUnsafe ? "__New()" : $"new {type}()").AppendLine(";");
				sb.AppendLine("                    break;");
			}
			else
			{
				sb.Append("                    throw new global::System.InvalidOperationException(")
					.Append(Literal($"'{type.Replace("global::", string.Empty)}' has no parameterless constructor."))
					.AppendLine(");");
			}

			sb.AppendLine("            }");

			if (record.Columns.Items.Any(static column => column.Setter != SetterKind.None))
			{
				sb.AppendLine();
				sb.AppendLine("            global::System.ReadOnlySpan<int> c = plan.ColumnOrdinals;");
				for (int i = 0; i < record.Columns.Length; i++)
				{
					ColumnModel column = record.Columns[i];
					string index = i.ToString(CultureInfo.InvariantCulture);
					string value = column.Value is null
						? $"global::System.Data.DataRecordValue.Read<{column.TypeName}>(reader, c[{index}])"
						: Wrap(column.Value, $"global::System.Data.DataRecordValue.Read<{column.Value.PrimitiveTypeName}>(reader, c[{index}])");
					switch (column.Setter)
					{
						case SetterKind.Direct:
							sb.Append("            if (c[").Append(index).Append("] >= 0 && !reader.IsDBNull(c[").Append(index).Append("])) record.").Append(Identifiers.Member(column.PropertyName)).Append(" = ").Append(value).AppendLine(";");
							break;
						case SetterKind.UnsafeAccessor:
							sb.Append("            if (c[").Append(index).Append("] >= 0 && !reader.IsDBNull(c[").Append(index).Append("])) __Set_").Append(column.PropertyName).Append('(').Append(reference).Append(", ").Append(value).AppendLine(");");
							break;
						default:
							break;
					}
				}
			}

			sb.AppendLine();
			sb.AppendLine("            return record;");
			sb.AppendLine("        }");
			sb.AppendLine();
		}

		private static void EmitGetValue(StringBuilder sb, RecordModel record)
		{
			sb.Append("        public override object? GetValue(").Append(record.FullyQualifiedName).AppendLine(" record, int column) => column switch");
			sb.AppendLine("        {");
			for (int i = 0; i < record.Columns.Length; i++)
			{
				// Cast each arm: without it the switch takes the arms' best common type, and an int key of a record that
				// also has a decimal column would come back as a decimal.
				ColumnModel column = record.Columns[i];
				string index = i.ToString(CultureInfo.InvariantCulture);
				sb.Append("            ").Append(index).Append(" => ").Append(column.Value switch
				{
					null => $"(object?)record.{Identifiers.Member(column.PropertyName)}",
					{ IsNullableStruct: true } value => $"record.{Identifiers.Member(column.PropertyName)} is {{ }} v{index} ? (object?)v{index}.{Identifiers.Member(value.ValueProperty)} : null",
					{ IsReference: true } value => $"(object?)record.{Identifiers.Member(column.PropertyName)}?.{Identifiers.Member(value.ValueProperty)}",
					{ } value => $"(object?)record.{Identifiers.Member(column.PropertyName)}.{Identifiers.Member(value.ValueProperty)}",
				}).AppendLine(",");
			}

			sb.AppendLine("            _ => throw new global::System.ArgumentOutOfRangeException(nameof(column)),");
			sb.AppendLine("        };");
			sb.AppendLine();
		}

		private static void EmitIncrementVersion(StringBuilder sb, RecordModel record)
		{
			sb.Append("        public override void IncrementVersion(").Append(record.FullyQualifiedName).AppendLine(" record)");
			sb.AppendLine("        {");
			foreach (ColumnModel column in record.Columns)
			{
				if (!column.IsVersion || record.IsValueType)
				{
					continue;
				}

				if (column.Setter == SetterKind.Direct)
				{
					sb.Append("            record.").Append(Identifiers.Member(column.PropertyName)).Append(" = record.").Append(Identifiers.Member(column.PropertyName)).AppendLine(" + 1;");
				}
				else
				{
					sb.Append("            __Set_").Append(column.PropertyName).Append("(record, record.").Append(Identifiers.Member(column.PropertyName)).AppendLine(" + 1);");
				}
			}

			sb.AppendLine("        }");
		}

		/// <summary>
		/// Writes <c>SetValue</c>: one case per database-generated column the record can assign. A struct record gets none:
		/// the record is passed by value, so there is nothing to refresh.
		/// </summary>
		private static void EmitSetValue(StringBuilder sb, RecordModel record)
		{
			sb.AppendLine();
			sb.Append("        public override void SetValue(").Append(record.FullyQualifiedName).AppendLine(" record, int column, object? value)");
			var cases = new StringBuilder();
			for (int i = 0; i < record.Columns.Length && !record.IsValueType; i++)
			{
				ColumnModel column = record.Columns[i];
				if (column.Generation == "None" || column.Setter == SetterKind.None)
				{
					continue;
				}

				string converted = column.Value switch
				{
					null => $"global::System.Data.DataRecordValue.Convert<{column.TypeName}>(value)",
					{ IsReference: true } or { IsNullableStruct: true } =>
						$"value is null || value is global::System.DBNull ? default({column.TypeName}){(column.Value.IsReference ? "!" : string.Empty)} : "
						+ Wrap(column.Value, $"global::System.Data.DataRecordValue.Convert<{column.Value.PrimitiveTypeName}>(value)"),
					{ } value => Wrap(value, $"global::System.Data.DataRecordValue.Convert<{value.PrimitiveTypeName}>(value)"),
				};

				cases.Append("                case ").Append(i.ToString(CultureInfo.InvariantCulture)).AppendLine(":");
				cases.Append("                    ")
					.Append(column.Setter == SetterKind.Direct ? $"record.{Identifiers.Member(column.PropertyName)} = {converted}" : $"__Set_{column.PropertyName}(record, {converted})")
					.AppendLine(";");
				cases.AppendLine("                    break;");
			}

			// No generated column: an empty body (an empty switch would warn CS1522 in every consumer build).
			sb.AppendLine("        {");
			if (cases.Length > 0)
			{
				sb.AppendLine("            switch (column)");
				sb.AppendLine("            {");
				sb.Append(cases);
				sb.AppendLine("            }");
			}

			sb.AppendLine("        }");
		}

		private static void EmitAccessors(StringBuilder sb, RecordModel record)
		{
			string type = record.FullyQualifiedName;

			for (int c = 0; c < record.Constructors.Length; c++)
			{
				ConstructorModel constructor = record.Constructors[c];
				if (!constructor.IsUnsafe)
				{
					continue;
				}

				sb.AppendLine();
				sb.Append("        ").Append(UnsafeAccessor).AppendLine("Constructor)]");
				sb.Append("        private static extern ").Append(type).Append(" __New").Append(c.ToString(CultureInfo.InvariantCulture)).Append('(')
					.Append(string.Join(", ", constructor.Parameters.Items.Select(static (p, i) => $"{p.TypeName} arg{i.ToString(CultureInfo.InvariantCulture)}")))
					.AppendLine(");");
			}

			if (record.HasParameterlessConstructor && record.ParameterlessIsUnsafe)
			{
				sb.AppendLine();
				sb.Append("        ").Append(UnsafeAccessor).AppendLine("Constructor)]");
				sb.Append("        private static extern ").Append(type).AppendLine(" __New();");
			}

			foreach (ColumnModel column in record.Columns)
			{
				if (column.Setter != SetterKind.UnsafeAccessor)
				{
					continue;
				}

				sb.AppendLine();
				sb.Append("        ").Append(UnsafeAccessor).Append("Method, Name = ").Append(Literal("set_" + column.PropertyName)).AppendLine(")]");
				sb.Append("        private static extern void __Set_").Append(column.PropertyName).Append('(')
					.Append(record.IsValueType ? "ref " : string.Empty).Append(record.IsValueType ? type : column.DeclaringType)
					.Append(" record, ").Append(column.TypeName).AppendLine(" value);");
			}
		}

		/// <summary>
		/// Reads constructor argument <paramref name="index"/>. A data value is read as its primitive and wrapped; one that
		/// can hold null (a class, or a <c>Nullable&lt;T&gt;</c>) is null for a <c>NULL</c> column.
		/// </summary>
		private static string Argument(ParameterModel parameter, string index)
		{
			if (parameter.Value is not { } value)
			{
				return $"global::System.Data.DataRecordValue.ReadArgument<{parameter.TypeName}>(reader, a[{index}], {Literal(parameter.Name)})";
			}

			if (value.IsReference || value.IsNullableStruct)
			{
				return $"reader.IsDBNull(a[{index}]) ? default({parameter.TypeName}){(value.IsReference ? "!" : string.Empty)} : "
					+ Wrap(value, $"global::System.Data.DataRecordValue.Read<{value.PrimitiveTypeName}>(reader, a[{index}])");
			}

			return Wrap(value, $"global::System.Data.DataRecordValue.ReadArgument<{value.PrimitiveTypeName}>(reader, a[{index}], {Literal(parameter.Name)})");
		}

		private static string Wrap(ValueColumnModel value, string primitive) =>
			string.Format(CultureInfo.InvariantCulture, value.WrapFormat, primitive);

		private static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);

		private static string Bool(bool value) => value ? "true" : "false";
	}
}
