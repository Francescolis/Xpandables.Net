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
/// What a <see cref="DataCommand"/> gives back besides rows: the rows it affected, and its output parameters and return
/// value, read by name.
/// </summary>
/// <remarks>Built by the repository; an application builds one to return it from a test double of
/// <see cref="IDataRepository{TData}"/>.</remarks>
public sealed class DataCommandResult
{
	private static readonly Dictionary<string, object?> s_none = new(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<string, object?> _outputs;

	/// <summary>Initializes a result.</summary>
	/// <param name="rowsAffected">The rows affected; <c>-1</c> when the provider does not report them.</param>
	/// <param name="outputs">The output parameters and the return value, by name — with or without its prefix (<c>@</c>,
	/// <c>:</c>, <c>?</c>), in any casing; <see cref="DBNull"/> is read as <see langword="null"/>. <see langword="null"/>
	/// for none.</param>
	/// <exception cref="ArgumentException">A name is blank, or two names are the same once their prefix is removed.</exception>
	public DataCommandResult(int rowsAffected, IReadOnlyDictionary<string, object?>? outputs = null)
	{
		RowsAffected = rowsAffected;
		if (outputs is null || outputs.Count == 0)
		{
			_outputs = s_none;
			return;
		}

		_outputs = new Dictionary<string, object?>(outputs.Count, StringComparer.OrdinalIgnoreCase);
		foreach (KeyValuePair<string, object?> output in outputs)
		{
			ArgumentException.ThrowIfNullOrWhiteSpace(output.Key, nameof(outputs));
			string name = DataCommand.Bare(output.Key);
			if (!_outputs.TryAdd(name, output.Value is DBNull ? null : output.Value))
			{
				throw new ArgumentException($"The output '{name}' is given twice.", nameof(outputs));
			}
		}
	}

	private DataCommandResult(int rowsAffected, Dictionary<string, object?> outputs)
	{
		RowsAffected = rowsAffected;
		_outputs = outputs;
	}

	/// <summary>Gets the rows affected, as the provider reports them; <c>-1</c> when it does not (<c>SET NOCOUNT ON</c>, a
	/// <c>SELECT</c>).</summary>
	public int RowsAffected { get; }

	/// <summary>Gets the value of an output, input-output or return-value parameter.</summary>
	/// <typeparam name="T">The type to read it as; a provider value is converted as a column's would be.</typeparam>
	/// <param name="name">The parameter's name, with or without its prefix, in any casing.</param>
	/// <returns>The value; <see langword="default"/> for <c>NULL</c>.</returns>
	/// <exception cref="ArgumentException">No output has that name (an input parameter has no value to read back).</exception>
	public T? GetOutput<T>(string name)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(name);
		string bare = DataCommand.Bare(name);
		return _outputs.TryGetValue(bare, out object? value)
			? DataScalarConverter.Convert<T>(value)
			: throw new ArgumentException($"The command has no output parameter '{bare}' (an input parameter has no value to read back).", nameof(name));
	}

	/// <summary>The result of a command that has run, its reader (if any) closed: the values of the parameters that are not
	/// inputs, by index — the binder adds one provider parameter per <see cref="SqlParameter"/>, in order.</summary>
	internal static DataCommandResult Read(DbCommand command, IReadOnlyList<SqlParameter> parameters, int rowsAffected)
	{
		Dictionary<string, object?>? outputs = null;
		for (int index = 0; index < parameters.Count; index++)
		{
			if (parameters[index].Direction is not ParameterDirection.Input)
			{
				object? value = command.Parameters[index].Value;
				(outputs ??= new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase))[DataCommand.Bare(parameters[index].Name)] =
					value is DBNull ? null : value;
			}
		}

		return new DataCommandResult(rowsAffected, outputs ?? s_none);
	}
}
