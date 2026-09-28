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
using System.Data.Common;

namespace System.Data;

/// <summary>
/// How one result-set shape feeds one data record: the constructor to call, the ordinal of each of its arguments and
/// the ordinal of each column the reader assigns. Built once per reader (or column range) and record type, so reading a
/// row costs a read and a conversion per bound column and no name lookup.
/// </summary>
public sealed class DataRecordPlan
{
	private readonly int[] _arguments;
	private readonly int[] _columns;

	private DataRecordPlan(int constructor, int[] arguments, int[] columns)
	{
		Constructor = constructor;
		_arguments = arguments;
		_columns = columns;
	}

	/// <summary>The constructor to call: -1 for the parameterless one, else an index in <see cref="DataRecordMetadata.Constructors"/>.</summary>
	public int Constructor { get; }

	/// <summary>The ordinal of each argument of <see cref="Constructor"/>.</summary>
	public ReadOnlySpan<int> ArgumentOrdinals => _arguments;

	/// <summary>
	/// The ordinal of each column of <see cref="DataRecordMetadata.Columns"/>; -1 when the result set lacks it, the
	/// property cannot be written or the constructor sets it.
	/// </summary>
	public ReadOnlySpan<int> ColumnOrdinals => _columns;

	/// <summary>Builds the plan of <paramref name="metadata"/> over the columns <c>[start, end)</c> of <paramref name="reader"/>.</summary>
	/// <param name="metadata">The record metadata.</param>
	/// <param name="reader">The reader.</param>
	/// <param name="start">The first column.</param>
	/// <param name="end">The column after the last one; -1 for the reader's field count.</param>
	/// <returns>The plan.</returns>
	/// <exception cref="InvalidOperationException">No constructor can be called, or no column feeds the record.</exception>
	public static DataRecordPlan Create(DataRecordMetadata metadata, DbDataReader reader, int start = 0, int end = -1)
	{
		ArgumentNullException.ThrowIfNull(metadata);
		ArgumentNullException.ThrowIfNull(reader);

		end = end < 0 ? reader.FieldCount : end;
		var ordinals = new Dictionary<string, int>(Math.Max(end - start, 0), StringComparer.OrdinalIgnoreCase);
		for (int i = start; i < end; i++)
		{
			ordinals.TryAdd(reader.GetName(i), i);
		}

		return Build(metadata, ordinals);
	}

	/// <summary>
	/// Builds the plan of <paramref name="metadata"/> over a column range that lists its columns in metadata order from
	/// <paramref name="start"/>, as a server projection that selects a whole entity does.
	/// </summary>
	/// <param name="metadata">The record metadata.</param>
	/// <param name="start">The ordinal of the first column.</param>
	/// <returns>The plan.</returns>
	/// <exception cref="InvalidOperationException">No constructor can be called.</exception>
	public static DataRecordPlan Sequential(DataRecordMetadata metadata, int start)
	{
		ArgumentNullException.ThrowIfNull(metadata);

		var ordinals = new Dictionary<string, int>(metadata.Columns.Count, StringComparer.OrdinalIgnoreCase);
		for (int i = 0; i < metadata.Columns.Count; i++)
		{
			ordinals.TryAdd(metadata.Columns[i].ColumnName, start + i);
		}

		return Build(metadata, ordinals);
	}

	/// <summary>A plan that binds nothing: the parameterless constructor and no column (a default value type).</summary>
	internal static DataRecordPlan Unbound(DataRecordMetadata metadata) =>
		new(-1, [], [.. Enumerable.Repeat(-1, metadata.Columns.Count)]);

	// The rules of the reflection mapper this replaces: the parameterless constructor when there is one, else the widest
	// constructor whose every parameter resolves; each writable column by its column name, then by its property name.
	private static DataRecordPlan Build(DataRecordMetadata metadata, Dictionary<string, int> ordinals)
	{
		int constructor = -1;
		int[] arguments = [];
		IReadOnlyList<string>? parameterNames = null;

		if (!metadata.HasParameterlessConstructor)
		{
			for (int c = 0; c < metadata.Constructors.Count; c++)
			{
				DataConstructorMetadata candidate = metadata.Constructors[c];
				if (constructor >= 0 && candidate.ParameterNames.Count <= arguments.Length)
				{
					continue;
				}

				if (Resolve(metadata, candidate, ordinals) is { } resolved)
				{
					constructor = c;
					arguments = resolved;
					parameterNames = candidate.ParameterNames;
				}
			}

			if (constructor < 0)
			{
				throw new InvalidOperationException($"No suitable public constructor was found for '{metadata.RecordType.FullName}'.");
			}
		}

		int[] columns = new int[metadata.Columns.Count];
		bool anyBound = false;
		for (int i = 0; i < columns.Length; i++)
		{
			DataColumnMetadata column = metadata.Columns[i];
			columns[i] = -1;
			if (!column.CanWrite || (parameterNames is not null && Contains(parameterNames, column.PropertyName)))
			{
				continue;
			}

			if (ordinals.TryGetValue(column.ColumnName, out int ordinal) || ordinals.TryGetValue(column.PropertyName, out ordinal))
			{
				columns[i] = ordinal;
				anyBound = true;
			}
		}

		// A record that receives no column would come back as a default instance, indistinguishable from real data.
		if (constructor < 0 && !anyBound)
		{
			throw new InvalidOperationException(
				$"No column of the result set maps to a writable property of '{metadata.RecordType.FullName}'. " +
				"Name the columns after the properties, or map them with [Column].");
		}

		return new DataRecordPlan(constructor, arguments, columns);
	}

	private static int[]? Resolve(DataRecordMetadata metadata, DataConstructorMetadata constructor, Dictionary<string, int> ordinals)
	{
		int[] resolved = new int[constructor.ParameterNames.Count];
		for (int p = 0; p < resolved.Length; p++)
		{
			int column = constructor.ParameterColumns[p];
			if (column >= 0 && ordinals.TryGetValue(metadata.Columns[column].ColumnName, out int ordinal))
			{
				resolved[p] = ordinal;
			}
			else if (ordinals.TryGetValue(constructor.ParameterNames[p], out ordinal))
			{
				resolved[p] = ordinal;
			}
			else
			{
				return null;
			}
		}

		return resolved;
	}

	private static bool Contains(IReadOnlyList<string> names, string name)
	{
		foreach (string candidate in names)
		{
			if (string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}

		return false;
	}
}
