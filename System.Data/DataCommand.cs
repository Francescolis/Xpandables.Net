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
namespace System.Data;

/// <summary>
/// A hand-written command — SQL text or a stored procedure — and its parameters.
/// </summary>
/// <remarks>Checked when it is created: the text is not blank; parameter names are unique, ignoring case and a leading
/// <c>@</c>, <c>:</c> or <c>?</c> (output values are read back by name); at most one <see cref="ParameterDirection.ReturnValue"/>;
/// an output or return value — or an input-output without a value — has a <see cref="SqlParameter.Type"/> or a
/// <see cref="SqlParameter.Configure"/>, without which the provider guesses its type (SQL Server: <c>nvarchar</c>) and the
/// value fails to convert.</remarks>
public sealed class DataCommand
{
	private DataCommand(string commandText, CommandType commandType, SqlParameter[] parameters, bool hasOutputs)
	{
		CommandText = commandText;
		CommandType = commandType;
		ParameterArray = parameters;
		Parameters = Array.AsReadOnly(parameters);
		HasOutputs = hasOutputs;
	}

	/// <summary>Gets the SQL, or the name of the procedure as the database knows it (<c>dbo.GetOrders</c>).</summary>
	public string CommandText { get; }

	/// <summary>Gets <see cref="CommandType.Text"/> or <see cref="CommandType.StoredProcedure"/>.</summary>
	public CommandType CommandType { get; }

	/// <summary>Gets the parameters, in the order they are bound.</summary>
	public IReadOnlyList<SqlParameter> Parameters { get; }

	/// <summary>The array <see cref="Parameters"/> wraps: the binder reads an array in place.</summary>
	internal SqlParameter[] ParameterArray { get; }

	/// <summary>Gets whether a parameter is not <see cref="ParameterDirection.Input"/>: its value comes back.</summary>
	internal bool HasOutputs { get; }

	/// <summary>A command of SQL text.</summary>
	/// <param name="sql">The SQL; values are parameters, never concatenated into it.</param>
	/// <param name="parameters">The parameters.</param>
	/// <returns>The command.</returns>
	/// <exception cref="ArgumentException">See the remarks of <see cref="DataCommand"/>.</exception>
	public static DataCommand Text(string sql, params IEnumerable<SqlParameter> parameters) =>
		Create(sql, CommandType.Text, parameters, nameof(sql));

	/// <summary>A call to a stored procedure, by name.</summary>
	/// <param name="name">The procedure's name, schema-qualified as the database expects.</param>
	/// <param name="parameters">The parameters, named as the procedure names them. On Oracle, ODP.NET binds them by position
	/// unless <c>OracleCommand.BindByName</c> is set: give them in the procedure's declaration order, or set <c>BindByName</c>
	/// with <see cref="Microsoft.Extensions.DependencyInjection.DataBuilder.ConfigureCommands"/>.</param>
	/// <returns>The command.</returns>
	/// <exception cref="ArgumentException">See the remarks of <see cref="DataCommand"/>.</exception>
	public static DataCommand Procedure(string name, params IEnumerable<SqlParameter> parameters) =>
		Create(name, CommandType.StoredProcedure, parameters, nameof(name));

	/// <summary>A parameter name without its prefix.</summary>
	internal static string Bare(string name) => name.TrimStart('@', ':', '?');

	/// <summary>SQL text over an array the caller has copied and does not keep: it becomes the command's parameters.</summary>
	internal static DataCommand TextOwning(string sql, SqlParameter[] parameters) =>
		Create(sql, CommandType.Text, parameters, nameof(sql));

	private static DataCommand Create(string text, CommandType commandType, IEnumerable<SqlParameter> parameters, string argument)
	{
		ArgumentNullException.ThrowIfNull(parameters);
		return Create(text, commandType, [.. parameters], argument);
	}

	private static DataCommand Create(string text, CommandType commandType, SqlParameter[] parameters, string argument)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(text, argument);

		// Two parameters at least can clash.
		HashSet<string>? names = parameters.Length > 1 ? new(StringComparer.OrdinalIgnoreCase) : null;
		bool returnValue = false;
		bool outputs = false;
		foreach (SqlParameter parameter in parameters)
		{
			ArgumentException.ThrowIfNullOrWhiteSpace(parameter.Name, nameof(parameters));
			string name = Bare(parameter.Name);
			if (name.Length == 0)
			{
				throw new ArgumentException($"The parameter name '{parameter.Name}' is only a prefix.", nameof(parameters));
			}

			if (names is not null && !names.Add(name))
			{
				throw new ArgumentException($"The parameter '{name}' is given twice: output values are read back by name.", nameof(parameters));
			}

			if (parameter.Direction is ParameterDirection.Input)
			{
				continue;
			}

			outputs = true;
			if (parameter.Direction is ParameterDirection.ReturnValue)
			{
				returnValue = !returnValue
					? true
					: throw new ArgumentException("A command has at most one return value.", nameof(parameters));
			}

			if (parameter.Type is null && parameter.Configure is null
				&& (parameter.Direction is not ParameterDirection.InputOutput || parameter.Value is null))
			{
				throw new ArgumentException(
					$"The parameter '{name}' comes back without a Type: the provider would guess its type and its value would not convert. Set Type (or Configure).",
					nameof(parameters));
			}
		}

		return new DataCommand(text, commandType, parameters, outputs);
	}
}
