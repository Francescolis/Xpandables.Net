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
/// value fails to convert. A <see cref="string"/> or <see cref="byte"/>[] output (or input-output) also needs a
/// <see cref="SqlParameter.Size"/> large enough for the value that comes back: SqlClient refuses a size of 0 and ODP.NET fails
/// on a buffer too small (<c>ORA-06502</c>); this is not checked here.</remarks>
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
	/// <remarks>The name is sent as SQL: never build it from user input. ODP.NET wraps it in <c>BEGIN name(…); END;</c> and
	/// Npgsql sends <c>CALL name(…)</c>; it may be schema-qualified or quoted, and is not checked beyond being not blank.</remarks>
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

		// A few names are compared pairwise; more go through a set. Neither allocates a name without its prefix.
		HashSet<string>? names = parameters.Length > PairwiseNames ? new(BareNameComparer.Instance) : null;
		bool returnValue = false;
		bool outputs = false;
		for (int index = 0; index < parameters.Length; index++)
		{
			SqlParameter parameter = parameters[index];
			ArgumentException.ThrowIfNullOrWhiteSpace(parameter.Name, nameof(parameters));
			ReadOnlySpan<char> name = BareSpan(parameter.Name);
			if (name.IsEmpty)
			{
				throw new ArgumentException($"The parameter name '{parameter.Name}' is only a prefix.", nameof(parameters));
			}

			if (names is not null ? !names.Add(parameter.Name) : IsGivenBefore(parameters, index, name))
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
					$"The parameter '{name}' comes back without a Type: the provider would guess its type and its value would not convert. Set Type (and Size for a string or binary output) or Configure.",
					nameof(parameters));
			}
		}

		return new DataCommand(text, commandType, parameters, outputs);
	}

	// Up to this many parameters, names are compared pairwise, without a set.
	private const int PairwiseNames = 8;

	private static ReadOnlySpan<char> BareSpan(string name) => name.AsSpan().TrimStart("@:?");

	// Whether a parameter before index has the name, ignoring case and prefix.
	private static bool IsGivenBefore(SqlParameter[] parameters, int index, ReadOnlySpan<char> name)
	{
		for (int before = 0; before < index; before++)
		{
			if (BareSpan(parameters[before].Name).Equals(name, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}

		return false;
	}

	// Parameter names compared without their prefix, ignoring case.
	private sealed class BareNameComparer : IEqualityComparer<string>
	{
		public static readonly BareNameComparer Instance = new();

		public bool Equals(string? x, string? y) =>
			BareSpan(x ?? string.Empty).Equals(BareSpan(y ?? string.Empty), StringComparison.OrdinalIgnoreCase);

		public int GetHashCode(string obj) => string.GetHashCode(BareSpan(obj), StringComparison.OrdinalIgnoreCase);
	}
}
