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
using System.Globalization;
using System.Generators;
using System.Text;

namespace System.Data;

public sealed partial class DataQueryArgsGenerator
{
	/// <summary>Writes the source of one argument type.</summary>
	private static class Emitter
	{
		public static string Emit(ArgsTypeModel info)
		{
			var sb = new StringBuilder(GeneratedText.Header([]));
			sb.AppendLine();

			int indent = 0;
			if (info.Namespace is not null)
			{
				sb.Append("namespace ").AppendLine(info.Namespace);
				sb.AppendLine("{");
				indent++;
			}

			foreach (ContainerModel container in info.Containers)
			{
				Indent(sb, indent).Append("partial ").Append(container.Keyword).Append(' ').AppendLine(Identifiers.Member(container.Name));
				Indent(sb, indent).AppendLine("{");
				indent++;
			}

			Indent(sb, indent).Append("partial ").Append(info.Keyword).Append(' ').Append(Identifiers.Member(info.Name));
			if (!info.ImplementsInterface)
			{
				sb.Append(" : global::System.Data.IDataQueryArgs");
			}

			sb.AppendLine();
			Indent(sb, indent).AppendLine("{");
			indent++;

			if (!info.DeclaresReadSlots)
			{
				Indent(sb, indent).AppendLine("/// <summary>Returns the argument slots, one per public property in declaration order.</summary>");
				Indent(sb, indent).Append("public object?[] ReadSlots() => new object?[] { ");
				sb.Append(string.Join(", ", info.Slots.Items.Select(static s => Identifiers.Member(s.Name))));
				sb.AppendLine(" };");
				sb.AppendLine();
			}

			Indent(sb, indent).AppendLine("/// <summary>Registers the slot order and the placeholder factory the compiled-query machinery relies on.</summary>");
			Indent(sb, indent).AppendLine("[global::System.Runtime.CompilerServices.ModuleInitializer]");
			Indent(sb, indent).AppendLine("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
			Indent(sb, indent).AppendLine("internal static void RegisterDataQueryArgs() =>");
			Indent(sb, indent + 1).Append("global::System.Data.DataQueryArgs.Register<").Append(info.FullName).AppendLine(">(static () =>");
			Indent(sb, indent + 2).Append("new ").Append(info.FullName).Append('(');

			// Constructor arguments, in parameter order: the marker of the matching int slot, default otherwise.
			var arguments = new string[info.Parameters.Length];
			for (int p = 0; p < arguments.Length; p++)
			{
				SlotModel? slot = null;
				int slotIndex = -1;
				for (int i = 0; i < info.Slots.Length; i++)
				{
					if (info.Slots[i].ParameterIndex == p)
					{
						slot = info.Slots[i];
						slotIndex = i;
						break;
					}
				}

				arguments[p] = slot is { IsInt: true }
					? $"global::System.Data.DataQueryArgs.PagingMarker({slotIndex.ToString(CultureInfo.InvariantCulture)})"
					// Typed: a bare default would also match a record's copy constructor when it is the only parameter.
					: $"default({info.Parameters[p].Type})!";
			}

			sb.Append(string.Join(", ", arguments)).Append(')');

			// Object initializer: the int slots that are not constructor parameters but have a setter (their marker), and
			// the required members the constructor does not set (their marker for an int slot, default otherwise).
			string[] initializers = [.. info.Slots.Items
				.Select(static (s, i) => (Slot: s, Index: i))
				.Where(static x => x.Slot.IsRequired || (x.Slot.IsInt && x.Slot.ParameterIndex < 0 && x.Slot.Settable))
				.Select(static x => x.Slot.IsInt
					? $"{Identifiers.Member(x.Slot.Name)} = global::System.Data.DataQueryArgs.PagingMarker({x.Index.ToString(CultureInfo.InvariantCulture)})"
					: $"{Identifiers.Member(x.Slot.Name)} = default!"),
				.. info.OtherRequiredMembers.Items.Select(static name => $"{Identifiers.Member(name)} = default!")];

			if (initializers.Length > 0)
			{
				sb.Append(" { ").Append(string.Join(", ", initializers)).Append(" }");
			}

			sb.AppendLine(",");
			Indent(sb, indent + 2)
				.Append("new string[] { ").Append(string.Join(", ", info.Slots.Items.Select(static s => $"\"{s.Name}\""))).Append(" }, ")
				.Append("new bool[] { ").Append(string.Join(", ", info.Slots.Items.Select(static s => s.IsNullable ? "true" : "false"))).AppendLine(" });");

			indent--;
			Indent(sb, indent).AppendLine("}");

			for (int i = 0; i < info.Containers.Length; i++)
			{
				indent--;
				Indent(sb, indent).AppendLine("}");
			}

			if (info.Namespace is not null)
			{
				sb.AppendLine("}");
			}

			return sb.ToString();
		}

		public static StringBuilder Indent(StringBuilder sb, int level) => sb.Append(' ', level * 4);
	}
}
