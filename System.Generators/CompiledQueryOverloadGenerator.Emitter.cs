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
using System.Text;

namespace System.Data;

public sealed partial class CompiledQueryOverloadGenerator
{
	/// <summary>Writes the overloads.</summary>
	private static class Emitter
	{
		/// <summary>The highest <c>CompiledDataQuery</c> and <c>CompiledDataUpdate</c> arity.</summary>
		private const int MaxArity = 8;

		private static readonly string[] _ordinals = ["first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth"];

		private static readonly (string Name, string Returns, string Summary)[] _operations =
		[
			("QueryAsync", "global::System.Collections.Generic.IAsyncEnumerable<TResult>", "Executes the compiled query and streams the results."),
			("QueryFirstOrDefaultAsync", "global::System.Threading.Tasks.Task<TResult?>", "Executes the compiled query and returns the first result, or the default value when there is none."),
			("QuerySingleOrDefaultAsync", "global::System.Threading.Tasks.Task<TResult?>", "Executes the compiled query and returns its single result, or the default value when there is none."),
			("CountAsync", "global::System.Threading.Tasks.Task<long>", "Executes the compiled query's COUNT statement."),
		];

		public static string Emit(TargetModel target)
		{
			StringBuilder sb = OpenClass(target);

			bool first = true;
			for (int arity = 0; arity <= MaxArity; arity++)
			{
				foreach ((string name, string returns, string summary) in _operations)
				{
					if (!first)
					{
						sb.Append('\n');
					}

					first = false;
					EmitMethod(sb, arity, name, returns, summary);
				}
			}

			sb.Append("}\n");
			return sb.ToString();
		}

		public static string EmitUpdates(TargetModel target)
		{
			StringBuilder sb = OpenClass(target);
			for (int arity = 0; arity <= MaxArity; arity++)
			{
				if (arity > 0)
				{
					sb.Append('\n');
				}

				EmitUpdateMethod(sb, arity);
			}

			sb.Append("}\n");
			return sb.ToString();
		}

		private static StringBuilder OpenClass(TargetModel target)
		{
			var sb = new StringBuilder();
			sb.Append(GeneratedText.Header([])).Append('\n');
			if (target.Namespace is not null)
			{
				sb.Append("namespace ").Append(target.Namespace).Append(";\n\n");
			}

			sb.Append(target.Accessibility).Append(" static partial class ").Append(target.Identifier).Append("\n{\n");
			return sb;
		}

		private static (string[] Types, string[] Args) Arguments(int arity)
		{
			string[] types = new string[arity];
			string[] args = new string[arity];
			for (int i = 0; i < arity; i++)
			{
				string suffix = arity == 1 ? string.Empty : (i + 1).ToString(CultureInfo.InvariantCulture);
				types[i] = "TArg" + suffix;
				args[i] = "arg" + suffix;
			}

			return (types, args);
		}

		private static void EmitUpdateMethod(StringBuilder sb, int arity)
		{
			(string[] types, string[] args) = Arguments(arity);
			string typeParameters = string.Join(", ", ["TData", .. types]);

			sb.Append("\t/// <summary>\n\t/// Executes the compiled update and returns the number of rows affected.\n\t/// </summary>\n");
			sb.Append("\t/// <param name=\"repository\">The repository to execute against.</param>\n");
			sb.Append("\t/// <param name=\"update\">The compiled update.</param>\n");
			for (int i = 0; i < arity; i++)
			{
				string slot = arity == 1 ? "the update's argument slot" : $"the update's {_ordinals[i]} argument slot";
				sb.Append("\t/// <param name=\"").Append(args[i]).Append("\">The value bound to ").Append(slot).Append(".</param>\n");
			}

			sb.Append("\t/// <param name=\"cancellationToken\">The cancellation token.</param>\n");
			sb.Append("\tpublic static global::System.Threading.Tasks.Task<int> UpdateAsync<").Append(typeParameters).Append(">(\n");
			sb.Append("\t\tthis global::System.Data.IDataRepository<TData> repository,\n");
			sb.Append("\t\tglobal::System.Data.CompiledDataUpdate<").Append(typeParameters).Append("> update,\n");
			for (int i = 0; i < arity; i++)
			{
				sb.Append("\t\t").Append(types[i]).Append(' ').Append(args[i]).Append(",\n");
			}

			sb.Append("\t\tglobal::System.Threading.CancellationToken cancellationToken = default)\n");
			sb.Append("\t\twhere TData : class\n\t{\n");
			sb.Append("\t\tglobal::System.ArgumentNullException.ThrowIfNull(repository);\n");
			sb.Append("\t\tglobal::System.ArgumentNullException.ThrowIfNull(update);\n");
			sb.Append("\t\treturn repository.UpdateAsync(update.Bind(").Append(string.Join(", ", args)).Append("), cancellationToken);\n");
			sb.Append("\t}\n");
		}

		private static void EmitMethod(StringBuilder sb, int arity, string name, string returns, string summary)
		{
			(string[] types, string[] args) = Arguments(arity);

			string typeParameters = string.Join(", ", ["TData", .. types, "TResult"]);

			sb.Append("\t/// <summary>\n\t/// ").Append(summary).Append("\n\t/// </summary>\n");
			sb.Append("\t/// <param name=\"repository\">The repository to execute against.</param>\n");
			sb.Append("\t/// <param name=\"query\">The compiled query.</param>\n");
			for (int i = 0; i < arity; i++)
			{
				string slot = arity == 1 ? "the query's argument slot" : $"the query's {_ordinals[i]} argument slot";
				sb.Append("\t/// <param name=\"").Append(args[i]).Append("\">The value bound to ").Append(slot).Append(".</param>\n");
			}

			sb.Append("\t/// <param name=\"cancellationToken\">The cancellation token.</param>\n");
			sb.Append("\tpublic static ").Append(returns).Append(' ').Append(name).Append('<').Append(typeParameters).Append(">(\n");
			sb.Append("\t\tthis global::System.Data.IDataRepository<TData> repository,\n");
			sb.Append("\t\tglobal::System.Data.CompiledDataQuery<").Append(typeParameters).Append("> query,\n");
			for (int i = 0; i < arity; i++)
			{
				sb.Append("\t\t").Append(types[i]).Append(' ').Append(args[i]).Append(",\n");
			}

			sb.Append("\t\tglobal::System.Threading.CancellationToken cancellationToken = default)\n");
			sb.Append("\t\twhere TData : class\n\t{\n");
			sb.Append("\t\tglobal::System.ArgumentNullException.ThrowIfNull(repository);\n");
			sb.Append("\t\tglobal::System.ArgumentNullException.ThrowIfNull(query);\n");
			sb.Append("\t\treturn repository.").Append(name).Append("(query.Bind(").Append(string.Join(", ", args)).Append("), cancellationToken);\n");
			sb.Append("\t}\n");
		}
	}
}
