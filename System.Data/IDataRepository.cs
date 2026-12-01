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

using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;

namespace System.Data;

/// <summary>
/// Marker interface for ADO.NET data repository types. Used for dependency injection 
/// registration and type discovery.
/// </summary>
public interface IDataRepository : IDisposable, IAsyncDisposable;

/// <summary>
/// Defines a generic repository interface for performing ADO.NET database operations on data.
/// </summary>
/// <remarks>
/// <para>
/// This interface provides methods for querying, inserting, updating, and deleting data
/// using ADO.NET with parameterized SQL. It supports <see cref="IDataQuery{Tdata, TResult}"/>
/// for type-safe query building and <see cref="DataUpdater{TSource}"/> for bulk updates.
/// </para>
/// <para>
/// Unlike an EF Core <c>DbContext</c>, this interface works directly with SQL and does not
/// track data changes. All operations are executed immediately against the database.
/// </para>
/// </remarks>
/// <typeparam name="TData">The type of data to manage. Must be a class with public properties.</typeparam>
public interface IDataRepository<TData> : IDataRepository
	where TData : class
{
	/// <summary>
	/// Asynchronously retrieves data matching the query.
	/// </summary>
	/// <typeparam name="TResult">The type of the result projected by the query.</typeparam>
	/// <param name="query">The query defining filtering, ordering, and paging.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>An async enumerable of matching results.</returns>
	IAsyncEnumerable<TResult> QueryAsync<TResult>(IDataQuery<TData, TResult> query, CancellationToken cancellationToken = default);

	/// <summary>
	/// Executes an asynchronous, paged query using the specified query and returns a sequence of results.
	/// </summary>
	/// <remarks>Use this method to efficiently retrieve large datasets in pages without loading all results
	/// into memory at once. The returned enumerable supports asynchronous iteration and paging, which is suitable for
	/// scenarios where data volume may be significant.
	/// <para>The total comes from a <c>COUNT(*) OVER()</c> column of the page, in the same command. Asked before the
	/// enumeration, the pagination starts the read: it opens the page's reader and reads the first row, and the reader stays
	/// open for the enumeration, which goes on from that row. Like any read in progress, it holds the scope's connection:
	/// enumerate the sequence or dispose it (<c>await using</c>) before the next operation on the scope.</para></remarks>
	/// <typeparam name="TResult">The type of the result elements returned by the query.</typeparam>
	/// <param name="query">The query that defines the criteria and projection for the query operation.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous query operation.</param>
	/// <returns>An asynchronous paged enumerable that yields result elements of type TResult according to the specified query
	/// query.</returns>
	IAsyncPagedEnumerable<TResult> QueryPagedAsync<TResult>(
		IDataQuery<TData, TResult> query, CancellationToken cancellationToken = default);

	/// <summary>
	/// Asynchronously retrieves a single data matching the query, or throws if not exactly one.
	/// </summary>
	/// <typeparam name="TResult">The type of the result.</typeparam>
	/// <param name="query">The query.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The single matching result.</returns>
	/// <exception cref="InvalidOperationException">Thrown when zero or more than one result exists.</exception>
	Task<TResult> QuerySingleAsync<TResult>(IDataQuery<TData, TResult> query, CancellationToken cancellationToken = default);

	/// <summary>
	/// Asynchronously retrieves a single data matching the query, or default if none exists.
	/// </summary>
	/// <typeparam name="TResult">The type of the result.</typeparam>
	/// <param name="query">The query.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The single matching result, or default if none found.</returns>
	/// <exception cref="InvalidOperationException">Thrown when more than one result exists.</exception>
	Task<TResult?> QuerySingleOrDefaultAsync<TResult>(IDataQuery<TData, TResult> query, CancellationToken cancellationToken = default);

	/// <summary>
	/// Asynchronously retrieves the first data matching the query.
	/// </summary>
	/// <typeparam name="TResult">The type of the result.</typeparam>
	/// <param name="query">The query.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The first matching result.</returns>
	/// <exception cref="InvalidOperationException">Thrown when no results exist.</exception>
	Task<TResult> QueryFirstAsync<TResult>(IDataQuery<TData, TResult> query, CancellationToken cancellationToken = default);

	/// <summary>
	/// Asynchronously retrieves the first data matching the query, or default if none exists.
	/// </summary>
	/// <typeparam name="TResult">The type of the result.</typeparam>
	/// <param name="query">The query.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The first matching result, or default if none found.</returns>
	Task<TResult?> QueryFirstOrDefaultAsync<TResult>(IDataQuery<TData, TResult> query, CancellationToken cancellationToken = default);

	/// <summary>
	/// Asynchronously counts data matching the query.
	/// </summary>
	/// <typeparam name="TResult">The result type (used for query compatibility).</typeparam>
	/// <param name="query">The query.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The count of matching data.</returns>
	Task<long> CountAsync<TResult>(IDataQuery<TData, TResult> query, CancellationToken cancellationToken = default);

	/// <summary>
	/// Reads several queries at once — of this repository's data or of any other — and returns the rows of each.
	/// </summary>
	/// <param name="cancellationToken">A token to cancel the read.</param>
	/// <param name="queries">Two or more queries, each given once.</param>
	/// <returns>The results, read back by query with <see cref="DataResults.Of{TData, TResult}"/>.</returns>
	/// <remarks>Where the provider batches commands (<see cref="Common.DbConnection.CanCreateBatch"/>: Npgsql, SqlClient,
	/// MySqlConnector) the queries travel in one round trip; otherwise they run one after the other, with the same
	/// results. The interceptors observe each query as if it ran alone.</remarks>
	/// <exception cref="ArgumentNullException"><paramref name="queries"/> or one of them is <see langword="null"/>.</exception>
	/// <exception cref="ArgumentException">Fewer than two queries, or one given twice: <c>QueryAsync(query)</c> reads
	/// one.</exception>
	Task<DataResults> QueryAsync(CancellationToken cancellationToken, params IDataQuery[] queries);

	/// <summary>
	/// Asynchronously checks if any data matches the query.
	/// </summary>
	/// <typeparam name="TResult">The result type (used for query compatibility).</typeparam>
	/// <param name="query">The query.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns><see langword="true"/> if any data matches; otherwise, <see langword="false"/>.</returns>
	Task<bool> ExistsAsync<TResult>(IDataQuery<TData, TResult> query, CancellationToken cancellationToken = default);

	/// <summary>
	/// Executes a raw SQL query and returns results.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A raw query reads the one result set of its command: a further result set with columns throws
	/// <see cref="InvalidOperationException"/> after the last row (a consumer that stops early stops the check), and a parameter that is
	/// not <see cref="ParameterDirection.Input"/> throws <see cref="ArgumentException"/> — use <c>ExecuteAsync(DataCommand)</c> or
	/// <c>QueryMultipleAsync(DataCommand)</c> for those.
	/// </para>
	/// <para>
	/// The parameters are checked as <see cref="DataCommand.Text"/> checks them: unique names (ignoring case and a leading <c>@</c>,
	/// <c>:</c> or <c>?</c>), no name that is only a prefix. The arguments are checked when the method is called; the command is sent when the sequence is enumerated.
	/// </para>
	/// </remarks>
	/// <typeparam name="TResult">The type to map results to.</typeparam>
	/// <param name="sql">The SQL query to execute.</param>
	/// <param name="parameters">Optional parameters for the query.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>An async enumerable of results.</returns>
	IAsyncEnumerable<TResult> QueryRawAsync<TResult>(string sql, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);

	/// <summary>
	/// Executes a raw SQL query and maps each row using a custom mapper function.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A raw query reads the one result set of its command: a further result set with columns throws
	/// <see cref="InvalidOperationException"/> after the last row (a consumer that stops early stops the check), and a parameter that is
	/// not <see cref="ParameterDirection.Input"/> throws <see cref="ArgumentException"/> — use <c>ExecuteAsync(DataCommand)</c> or
	/// <c>QueryMultipleAsync(DataCommand)</c> for those.
	/// </para>
	/// <para>
	/// The parameters are checked as <see cref="DataCommand.Text"/> checks them: unique names (ignoring case and a leading <c>@</c>,
	/// <c>:</c> or <c>?</c>), no name that is only a prefix. The arguments are checked when the method is called; the command is sent when the sequence is enumerated.
	/// </para>
	/// <para>
	/// Use this overload when the default property-name-based mapping is insufficient,
	/// such as when working with constructor-based DTOs, computed columns, or complex projections.
	/// </para>
	/// <para>
	/// The <paramref name="mapper"/> delegate receives the <see cref="Common.DbDataReader"/> positioned
	/// on the current row and must return a fully constructed <typeparamref name="TResult"/> instance.
	/// The reader is only valid during the delegate invocation and must not be stored or used asynchronously.
	/// </para>
	/// </remarks>
	/// <typeparam name="TResult">The type of the result projected by the mapper.</typeparam>
	/// <param name="sql">The SQL query to execute.</param>
	/// <param name="mapper">A function that maps each <see cref="Common.DbDataReader"/> row to a <typeparamref name="TResult"/> instance.</param>
	/// <param name="parameters">Optional parameters for the query.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>An async enumerable of mapped results.</returns>
	IAsyncEnumerable<TResult> QueryRawAsync<TResult>(string sql, Func<Common.DbDataReader, TResult> mapper, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);

	/// <summary>
	/// Executes a raw SQL query and maps each row using an expression selector,
	/// reusing the same mapping pipeline as <see cref="DataQuery"/>-based queries.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A raw query reads the one result set of its command: a further result set with columns throws
	/// <see cref="InvalidOperationException"/> after the last row (a consumer that stops early stops the check), and a parameter that is
	/// not <see cref="ParameterDirection.Input"/> throws <see cref="ArgumentException"/> — use <c>ExecuteAsync(DataCommand)</c> or
	/// <c>QueryMultipleAsync(DataCommand)</c> for those.
	/// </para>
	/// <para>
	/// The parameters are checked as <see cref="DataCommand.Text"/> checks them: unique names (ignoring case and a leading <c>@</c>,
	/// <c>:</c> or <c>?</c>), no name that is only a prefix. The arguments are checked when the method is called; the command is sent when the sequence is enumerated.
	/// </para>
	/// <para>
	/// The raw SQL must select all columns required by the <typeparamref name="TData"/> entity type.
	/// The <paramref name="selector"/> expression is then applied client-side to project each
	/// materialized entity into <typeparamref name="TResult"/>.
	/// </para>
	/// <para>
	/// This overload is useful when you need the full expression-based mapping (including
	/// constructor binding and <see cref="System.ComponentModel.DataAnnotations.Schema.ColumnAttribute"/> resolution)
	/// but with hand-written SQL.
	/// </para>
	/// </remarks>
	/// <typeparam name="TResult">The type of the result projected by the selector.</typeparam>
	/// <param name="sql">The SQL query to execute. Must select all columns for the <typeparamref name="TData"/> entity.</param>
	/// <param name="selector">An expression that projects each <typeparamref name="TData"/> entity to a <typeparamref name="TResult"/> instance.</param>
	/// <param name="parameters">Optional parameters for the query.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>An async enumerable of projected results.</returns>
	IAsyncEnumerable<TResult> QueryRawAsync<TResult>(string sql, Linq.Expressions.Expression<Func<TData, TResult>> selector, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);

	/// <summary>
	/// Reads the one result set of a hand-written command, mapping each row by column name.
	/// </summary>
	/// <remarks>
	/// A further result set with columns throws <see cref="InvalidOperationException"/> after the last row (a consumer that stops early
	/// stops the check); a parameter that is not <see cref="ParameterDirection.Input"/> throws <see cref="ArgumentException"/>; a
	/// procedure on SQLite throws <see cref="NotSupportedException"/>. The arguments are checked when the method is called; the command is sent when the sequence is enumerated.
	/// </remarks>
	/// <typeparam name="TResult">The type to map results to.</typeparam>
	/// <param name="command">The command.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>An async enumerable of results.</returns>
	IAsyncEnumerable<TResult> QueryRawAsync<TResult>(DataCommand command, CancellationToken cancellationToken = default);

	/// <summary>
	/// Reads the one result set of a hand-written command, mapping each row with <paramref name="mapper"/>.
	/// </summary>
	/// <remarks>
	/// A further result set with columns throws <see cref="InvalidOperationException"/> after the last row (a consumer that stops early
	/// stops the check); a parameter that is not <see cref="ParameterDirection.Input"/> throws <see cref="ArgumentException"/>; a
	/// procedure on SQLite throws <see cref="NotSupportedException"/>. The arguments are checked when the method is called; the command is sent when the sequence is enumerated.
	/// </remarks>
	/// <typeparam name="TResult">The type of the result projected by the mapper.</typeparam>
	/// <param name="command">The command.</param>
	/// <param name="mapper">Maps the reader, positioned on a row, to a result; the reader must not be kept.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>An async enumerable of mapped results.</returns>
	IAsyncEnumerable<TResult> QueryRawAsync<TResult>(DataCommand command, Func<Common.DbDataReader, TResult> mapper, CancellationToken cancellationToken = default);

	/// <summary>
	/// Executes a raw SQL command (INSERT, UPDATE, DELETE).
	/// </summary>
	/// <remarks>
	/// <para>
	/// The parameters are checked as <see cref="DataCommand.Text"/> checks them: unique names (ignoring case and a leading <c>@</c>,
	/// <c>:</c> or <c>?</c>), no name that is only a prefix. The arguments are checked when the task runs; the command runs once.
	/// </para>
	/// <para>A parameter that is not <see cref="ParameterDirection.Input"/> throws <see cref="ArgumentException"/>: its value could not be given back.</para>
	/// </remarks>
	/// <param name="sql">The SQL command to execute.</param>
	/// <param name="parameters">Optional parameters for the command.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The number of rows affected.</returns>
	Task<int> ExecuteAsync(string sql, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);

	/// <summary>
	/// Runs a hand-written command — SQL text or a stored procedure — with <c>ExecuteNonQuery</c>.
	/// </summary>
	/// <remarks>
	/// <para>Rows the command returns are not read: use <c>QueryMultipleAsync</c> for them. The result gives the rows affected
	/// and the values of the output, input-output and return-value parameters, read by name.</para>
	/// <para>A stored procedure is not supported on SQLite (<see cref="NotSupportedException"/>).</para>
	/// </remarks>
	/// <param name="command">The command to run.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The rows affected and the output parameters.</returns>
	Task<DataCommandResult> ExecuteAsync(DataCommand command, CancellationToken cancellationToken = default);

	/// <summary>
	/// Runs a hand-written command — SQL text or a stored procedure — that returns several result sets, and gives them back to
	/// be read in order, then its output parameters.
	/// </summary>
	/// <remarks>
	/// <para>The command runs when the task is awaited, and its reader is open when the task completes: read each result set
	/// with <see cref="DataResultSets.ReadAsync{T}(CancellationToken)"/> in the order the command returns them, then call
	/// <see cref="DataResultSets.CompleteAsync"/> for the rows affected and the output parameters. A result set left unread
	/// fails <see cref="DataResultSets.CompleteAsync"/>.</para>
	/// <para>The connection is busy until the result is disposed (<c>await using</c>). A stored procedure is not supported on
	/// SQLite (<see cref="NotSupportedException"/>).</para>
	/// </remarks>
	/// <param name="command">The command to run.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The result sets, to read in order.</returns>
	Task<DataResultSets> QueryMultipleAsync(DataCommand command, CancellationToken cancellationToken = default);

	/// <summary>
	/// Runs the stored procedure <paramref name="name"/> with <c>ExecuteNonQuery</c> and gives back the rows it affected, its
	/// output parameters and its return value: <c>ExecuteAsync(DataCommand.Procedure(name, parameters))</c>.
	/// </summary>
	/// <param name="name">The procedure's name, schema-qualified as the database expects (<c>dbo.CloseOrder</c>). The name is sent as SQL:
	/// never build it from user input.</param>
	/// <param name="parameters">Its parameters, named as the procedure names them. On Oracle, ODP.NET binds them by position
	/// unless <c>OracleCommand.BindByName</c> is set: give them in the procedure's declaration order, or set <c>BindByName</c>
	/// with <see cref="Microsoft.Extensions.DependencyInjection.DataBuilder.ConfigureCommands"/>. An output or a return value
	/// has a <see cref="SqlParameter.Type"/>.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The rows affected and the outputs, read with <see cref="DataCommandResult.GetOutput{T}(string)"/>.</returns>
	/// <remarks>Rows the procedure returns are not read: use <see cref="QueryProcedureMultipleAsync"/>. A blank name or
	/// parameters <see cref="DataCommand"/> refuses throw when the method is called; <see cref="NotSupportedException"/> and the
	/// database's errors come through the task.</remarks>
	/// <exception cref="ArgumentException">A blank name, or parameters <see cref="DataCommand"/> refuses: thrown when the method
	/// is called.</exception>
	/// <exception cref="NotSupportedException">The database is SQLite, which has no stored procedures: through the task.</exception>
	Task<DataCommandResult> ExecuteProcedureAsync(string name, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);

	/// <summary>
	/// Calls the stored procedure <paramref name="name"/> and reads its result sets in order, then its output parameters:
	/// <c>QueryMultipleAsync(DataCommand.Procedure(name, parameters))</c>.
	/// </summary>
	/// <param name="name">The procedure's name, schema-qualified as the database expects (<c>dbo.CloseOrder</c>). The name is sent as SQL:
	/// never build it from user input.</param>
	/// <param name="parameters">Its parameters, named as the procedure names them. On Oracle, ODP.NET binds them by position
	/// unless <c>OracleCommand.BindByName</c> is set: give them in the procedure's declaration order, or set <c>BindByName</c>
	/// with <see cref="Microsoft.Extensions.DependencyInjection.DataBuilder.ConfigureCommands"/>.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The result sets, to read in order.</returns>
	/// <remarks>A blank name or parameters <see cref="DataCommand"/> refuses throw when the method is called;
	/// <see cref="NotSupportedException"/> and the database's errors come through the task.</remarks>
	/// <exception cref="ArgumentException">A blank name, or parameters <see cref="DataCommand"/> refuses: thrown when the method
	/// is called.</exception>
	/// <exception cref="NotSupportedException">The database is SQLite, which has no stored procedures: through the task.</exception>
	Task<DataResultSets> QueryProcedureMultipleAsync(string name, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);

	/// <summary>
	/// Reads the one result set of the stored procedure <paramref name="name"/>, each row mapped as <see cref="QueryRawAsync{TResult}(DataCommand, CancellationToken)"/>
	/// maps it: <c>QueryRawAsync&lt;TResult&gt;(DataCommand.Procedure(name, parameters))</c>.
	/// </summary>
	/// <typeparam name="TResult">The type each row is mapped to.</typeparam>
	/// <param name="name">The procedure's name, schema-qualified as the database expects (<c>dbo.CloseOrder</c>). The name is sent as SQL:
	/// never build it from user input.</param>
	/// <param name="parameters">Its parameters, named as the procedure names them. On Oracle, ODP.NET binds them by position
	/// unless <c>OracleCommand.BindByName</c> is set: give them in the procedure's declaration order, or set <c>BindByName</c>
	/// with <see cref="Microsoft.Extensions.DependencyInjection.DataBuilder.ConfigureCommands"/>.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The rows, streamed.</returns>
	/// <remarks>A further result set with columns throws <see cref="InvalidOperationException"/> after the last row; a parameter
	/// that is not <c>Input</c> throws <see cref="ArgumentException"/> (use <see cref="ExecuteProcedureAsync"/> or
	/// <see cref="QueryProcedureMultipleAsync"/>). The arguments are checked when the method is called; the procedure runs when the
	/// sequence is enumerated.</remarks>
	/// <exception cref="ArgumentException">A blank name, parameters <see cref="DataCommand"/> refuses, or a parameter that is not <c>Input</c>.</exception>
	/// <exception cref="NotSupportedException">The database is SQLite, which has no stored procedures.</exception>
	IAsyncEnumerable<TResult> QueryProcedureAsync<TResult>(string name, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);

	/// <summary>
	/// Reads the one result set of the stored procedure <paramref name="name"/>, each row mapped by <paramref name="mapper"/>:
	/// <see cref="QueryRawAsync{TResult}(DataCommand, Func{Common.DbDataReader, TResult}, CancellationToken)"/>.
	/// </summary>
	/// <typeparam name="TResult">The type each row is mapped to.</typeparam>
	/// <param name="name">The procedure's name, schema-qualified as the database expects (<c>dbo.CloseOrder</c>). The name is sent as SQL:
	/// never build it from user input.</param>
	/// <param name="mapper">Maps the current row of the reader.</param>
	/// <param name="parameters">Its parameters, named as the procedure names them. On Oracle, ODP.NET binds them by position
	/// unless <c>OracleCommand.BindByName</c> is set: give them in the procedure's declaration order, or set <c>BindByName</c>
	/// with <see cref="Microsoft.Extensions.DependencyInjection.DataBuilder.ConfigureCommands"/>.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The rows, streamed.</returns>
	/// <remarks>A further result set with columns throws <see cref="InvalidOperationException"/> after the last row; a parameter
	/// that is not <c>Input</c> throws <see cref="ArgumentException"/> (use <see cref="ExecuteProcedureAsync"/> or
	/// <see cref="QueryProcedureMultipleAsync"/>). The arguments are checked when the method is called; the procedure runs when the
	/// sequence is enumerated.</remarks>
	/// <exception cref="ArgumentException">A blank name, parameters <see cref="DataCommand"/> refuses, or a parameter that is not <c>Input</c>.</exception>
	/// <exception cref="ArgumentNullException"><paramref name="mapper"/> is <see langword="null"/>.</exception>
	/// <exception cref="NotSupportedException">The database is SQLite, which has no stored procedures.</exception>
	IAsyncEnumerable<TResult> QueryProcedureAsync<TResult>(string name, Func<Common.DbDataReader, TResult> mapper, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);

	/// <summary>
	/// Inserts a single data into the database.
	/// </summary>
	/// <param name="data">The data to insert.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The number of rows affected (typically 1).</returns>
	/// <remarks>The entity's generated columns (identity, computed, <c>[Timestamp]</c>) are read back into it in the same round
	/// trip.</remarks>
	Task<int> InsertAsync(TData data, CancellationToken cancellationToken = default);

	/// <summary>
	/// Inserts multiple data into the database in a batch.
	/// </summary>
	/// <param name="data">The data to insert.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The number of rows affected.</returns>
	Task<int> InsertAsync(IEnumerable<TData> data, CancellationToken cancellationToken = default);

	/// <summary>
	/// Inserts <paramref name="data"/>, or updates the row that has its conflict key: every column that is not a key, not
	/// generated and not a concurrency token takes the entity's value, and each <c>[ConcurrencyCheck]</c> version is
	/// incremented. SQL Server and Oracle write a <c>MERGE</c>, PostgreSQL and SQLite <c>INSERT … ON CONFLICT</c>, MySQL
	/// <c>INSERT … ON DUPLICATE KEY UPDATE</c> (which matches every unique key of the table).
	/// </summary>
	/// <param name="data">The entity.</param>
	/// <param name="conflictKey">Selects the unique properties a row is matched on (<c>x =&gt; x.Code</c>), or
	/// <see langword="null"/> for the entity's key.</param>
	/// <param name="cancellationToken">A token to cancel the operation; pass it by name.</param>
	/// <returns>The rows the provider reports affected (MySQL counts an updated row twice).</returns>
	/// <exception cref="InvalidOperationException">A conflict-key column is generated by the database, or the record has
	/// no key and no conflict key is given.</exception>
	/// <exception cref="NotSupportedException"><paramref name="conflictKey"/> selects something other than properties.</exception>
	/// <remarks>Generated columns are not read back: query the row for them. The update does not match on the concurrency
	/// token the entity holds.</remarks>
	Task<int> UpsertAsync(TData data, Expression<Func<TData, object?>>? conflictKey = null, CancellationToken cancellationToken = default);

	/// <summary>
	/// Upserts every entity of <paramref name="data"/> (see <see cref="UpsertAsync(TData, Expression{Func{TData, object}}?, CancellationToken)"/>):
	/// in one statement, or in several within the database's limits, run in one transaction the call owns when none is
	/// active. The entities hold distinct conflict keys.
	/// </summary>
	/// <param name="data">The entities.</param>
	/// <param name="conflictKey">Selects the unique properties a row is matched on, or <see langword="null"/> for the entity's key.</param>
	/// <param name="cancellationToken">A token to cancel the operation; pass it by name.</param>
	/// <returns>The rows the provider reports affected.</returns>
	/// <exception cref="InvalidOperationException">A conflict-key column is generated by the database, or the record has
	/// no key and no conflict key is given.</exception>
	/// <exception cref="NotSupportedException"><paramref name="conflictKey"/> selects something other than properties.</exception>
	Task<int> UpsertAsync(IEnumerable<TData> data, Expression<Func<TData, object?>>? conflictKey = null, CancellationToken cancellationToken = default);

	/// <summary>
	/// Inserts the specified data and returns the identity value generated by the data store.
	/// </summary>
	/// <typeparam name="TIdentity">The type of the identity value returned after insertion, such as an integer, GUID, string, or any other type supported by the backing data store.</typeparam>
	/// <param name="data">The data to insert into the data store. Cannot be null.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous operation.</param>
	/// <returns>A task that represents the asynchronous insert operation. The task result contains the identity value generated
	/// for the inserted data.</returns>
	/// <remarks>The entity's generated columns (identity, computed, <c>[Timestamp]</c>) are read back into it in the same round
	/// trip.</remarks>
	Task<TIdentity> InsertAsync<TIdentity>(
		TData data,
		CancellationToken cancellationToken = default);

	/// <summary>
	/// Updates data matching the query using the provided updater.
	/// </summary>
	/// <param name="query">The query defining which data to update.</param>
	/// <param name="updater">The updater defining the SET clauses.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The number of rows affected.</returns>
	/// <remarks>The statement is written from the query's predicate (<c>UPDATE … SET … WHERE …</c>); a query without a
	/// predicate updates every row.</remarks>
	/// <exception cref="InvalidOperationException">The updater has no property update, or the query reads from a custom
	/// <see cref="DataQuerySource"/>.</exception>
	/// <exception cref="NotSupportedException">The query has a join, <c>Skip</c>, <c>Take</c>, <c>Top</c>, an ordering, a
	/// grouping, <c>Having</c> or <c>Distinct</c>: the statement would reach rows the query excludes. Select the keys with
	/// the query, then filter on them.</exception>
	Task<int> UpdateAsync(IDataQuery<TData, TData> query, DataUpdater<TData> updater, CancellationToken cancellationToken = default);

	/// <summary>
	/// Executes a compiled update: the statement produced when the update first met this repository's SQL builder is
	/// reused with the bound argument values.
	/// </summary>
	/// <param name="update">The bound update, from <c>Bind</c> on a <see cref="CompiledDataUpdateBase{TData}"/>.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The number of rows affected.</returns>
	/// <remarks>The default implementation hands the bound filter and the updater to
	/// <see cref="UpdateAsync(IDataQuery{TData, TData}, DataUpdater{TData}, CancellationToken)"/>, which translates them
	/// again into the same statement. <see cref="DataRepository{TData}"/> executes the cached statement instead, without
	/// calling that method: a subclass that changes what it does (a tenant filter, an audit) overrides this method too.</remarks>
	/// <exception cref="ArgumentNullException"><paramref name="update"/> is <see langword="null"/>.</exception>
	Task<int> UpdateAsync(BoundDataUpdate<TData> update, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(update);
		return UpdateAsync(update.Query, update.Updater, cancellationToken);
	}

	/// <summary>
	/// Deletes data matching the query.
	/// </summary>
	/// <param name="query">The query defining which data to delete.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The number of rows affected.</returns>
	/// <remarks>The statement is written from the query's predicate (<c>DELETE FROM … WHERE …</c>); a query without a
	/// predicate deletes every row.</remarks>
	/// <exception cref="InvalidOperationException">The query reads from a custom <see cref="DataQuerySource"/>.</exception>
	/// <exception cref="NotSupportedException">The query has a join, <c>Skip</c>, <c>Take</c>, <c>Top</c>, an ordering, a
	/// grouping, <c>Having</c> or <c>Distinct</c>: the statement would reach rows the query excludes. Select the keys with
	/// the query, then filter on them.</exception>
	Task<int> DeleteAsync(IDataQuery<TData, TData> query, CancellationToken cancellationToken = default);

	/// <summary>
	/// Updates <paramref name="entity"/> by its key, with optimistic concurrency: the row must still hold the concurrency
	/// tokens the entity holds. Each <c>[ConcurrencyCheck]</c> version is incremented in the row and on the entity.
	/// </summary>
	/// <param name="entity">The entity.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>A task that completes when the row is updated.</returns>
	/// <exception cref="DBConcurrencyException">No row matched: it was deleted, or changed since the entity was read.</exception>
	/// <exception cref="InvalidOperationException">The record has no key, or nothing to update.</exception>
	/// <remarks>The entity's generated columns (computed, <c>[Timestamp]</c>) are read back into it in the same round trip.</remarks>
	Task UpdateAsync(TData entity, CancellationToken cancellationToken = default);

	/// <summary>
	/// Deletes <paramref name="entity"/> by its key, with optimistic concurrency: the row must still hold the concurrency
	/// tokens the entity holds.
	/// </summary>
	/// <param name="entity">The entity.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>A task that completes when the row is deleted.</returns>
	/// <exception cref="DBConcurrencyException">No row matched: it was already deleted, or changed since the entity was read.</exception>
	/// <exception cref="InvalidOperationException">The record has no key.</exception>
	Task DeleteAsync(TData entity, CancellationToken cancellationToken = default);
}
