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
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace System.Linq;

public sealed partial class PagedOperatorGenerator
{
	private static class Emitter
	{
		private const string NewLine = "\r\n";

		private const string ProjectionRemarks =
			"/// <remarks>The returned sequence exposes the source's pagination unchanged: the operator keeps the source's items one for one, in order.</remarks>";

		private const string ReshapingRemarks =
			"/// <remarks>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</remarks>";

		internal static void Emit(SourceProductionContext context, GenerationPlan plan)
		{
			foreach (DiagnosticInfo diagnostic in plan.Diagnostics.Items)
			{
				context.ReportDiagnostic(diagnostic.ToDiagnostic());
			}

			if (!plan.Diagnostics.Items.IsEmpty)
			{
				return;
			}

			foreach (IGrouping<string, OperatorSpec> target in plan.Operators.Items
				.GroupBy(static o => o.TargetClass, StringComparer.Ordinal)
				.OrderBy(static g => g.Key, StringComparer.Ordinal))
			{
				context.AddSource(
					target.Key + ".PagedOperators.g.cs",
					SourceText.From(Render(target.Key, target), Encoding.UTF8));
			}
		}

		private static string Render(string className, IEnumerable<OperatorSpec> operators)
		{
			var sb = new StringBuilder();
			sb.Append(GeneratedText.Header([]));
			Line(sb, string.Empty);
			Line(sb, "namespace System.Linq;");
			Line(sb, string.Empty);

			if (className == Parser.FallbackClass)
			{
				Line(sb, "/// <summary>Paged overloads of <see cref=\"global::System.Linq.AsyncEnumerable\"/> operators that no class owns yet.</summary>");
			}

			Line(sb, "public static partial class " + className);
			Line(sb, "{");

			bool first = true;
			foreach (OperatorSpec spec in operators)
			{
				if (!first)
				{
					Line(sb, string.Empty);
				}

				first = false;
				Method(sb, spec);
			}

			Line(sb, "}");
			return sb.ToString();
		}

		private static void Method(StringBuilder sb, OperatorSpec spec)
		{
			string typeParams = spec.TypeParams.Items.IsEmpty ? string.Empty : "<" + string.Join(", ", spec.TypeParams.Items) + ">";

			Line(sb, "\t/// <inheritdoc cref=\"" + spec.Cref + "\"/>");
			Line(sb, "\t" + (spec.Shape == OperatorShape.Project ? ProjectionRemarks : ReshapingRemarks));
			Line(sb, "\tpublic static " + spec.ReturnType + " " + spec.Name + typeParams + "(");

			var parameters = new List<string> { "this " + spec.ReceiverType + " " + spec.ReceiverName };
			parameters.AddRange(spec.Params.Items.Select(static p =>
				(p.IsParams ? "params " : string.Empty) + p.Type + " " + p.Name + (p.DefaultValue is null ? string.Empty : " = " + p.DefaultValue)));

			for (int i = 0; i < parameters.Count; i++)
			{
				sb.Append("\t\t").Append(parameters[i]).Append(i == parameters.Count - 1 ? ")" : ",");
				if (i < parameters.Count - 1 || spec.Constraints.Items.Length > 0)
				{
					sb.Append(NewLine);
				}
			}

			for (int i = 0; i < spec.Constraints.Items.Length; i++)
			{
				sb.Append("\t\t").Append(spec.Constraints.Items[i]);
				if (i < spec.Constraints.Items.Length - 1)
				{
					sb.Append(NewLine);
				}
			}

			Line(sb, " =>");

			string wrap = spec.Shape switch
			{
				OperatorShape.Project => "Project",
				OperatorShape.WrapOrdered => "WrapOrdered",
				_ => "Wrap",
			};
			string arguments = string.Join(", ", new[] { spec.ReceiverName }.Concat(spec.Params.Items.Select(static p => p.Name)));

			Line(sb, "\t\tglobal::System.Linq.PagedOperators." + wrap + "(" + spec.ReceiverName + ",");
			Line(sb, "\t\t\tglobal::System.Linq.AsyncEnumerable." + spec.Name + typeParams + "(" + arguments + "));");
		}

		private static void Line(StringBuilder sb, string text) => sb.Append(text).Append(NewLine);
	}
}
