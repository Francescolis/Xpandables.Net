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
using System.Collections;
using System.Data.Common;

namespace System.Data;

/// <summary>
/// The result sets of one <see cref="DataCommand"/>, read in order, then its output parameters: from
/// <see cref="IDataRepository{TData}.QueryMultipleAsync(DataCommand, CancellationToken)"/>, or built in memory with
/// <see cref="FromMemory"/> for a test double.
/// </summary>
/// <remarks>
/// <para><see cref="ReadAsync{T}(CancellationToken)"/> reads the next result set with columns; one without columns (a
/// statement's count, MySQL's status) is skipped. <see cref="CompleteAsync"/> checks that no result set is left — one would
/// be lost — closes the reader and gives back the output parameters, which a provider fills only then.</para>
/// <para>The connection is busy until it is disposed: another command on the same connection fails on a provider without
/// multiple active result sets. Dispose it (<c>await using</c>); without <see cref="CompleteAsync"/> nothing is checked.</para>
/// <para>A failure of the command or of the mapper, or a cancellation, closes the result sets — the command's observation
/// reports the failure — and a later call throws <see cref="ObjectDisposedException"/>. The caller's mistakes
/// (<see cref="InvalidOperationException"/>: no result set left, a result set not read) do not close them. The type is not
/// thread-safe: one call at a time.</para>
/// </remarks>
public sealed class DataResultSets : IAsyncDisposable
{
	// A command's result sets: the reader, its command, the parameters to read back, the mapper and the observation's end.
	private readonly DbCommand? _command;
	private readonly DbDataReader? _reader;
	private readonly IReadOnlyList<SqlParameter> _parameters = [];
	private readonly IDataSqlMapper? _mapper;
	private readonly Func<Exception?, ValueTask>? _end;

	// Result sets built in memory (FromMemory): the rows of each, and the result CompleteAsync gives back.
	private readonly IEnumerable[]? _memory;
	private readonly DataCommandResult? _memoryResult;

	private int _read;
	private bool _onUnreadSet = true; // the reader starts on the first result set
	private bool _closed;
	private bool _readerClosed;

	internal DataResultSets(DbCommand command, DbDataReader reader, IReadOnlyList<SqlParameter> parameters, IDataSqlMapper mapper, Func<Exception?, ValueTask> end)
	{
		_command = command;
		_reader = reader;
		_parameters = parameters;
		_mapper = mapper;
		_end = end;
	}

	private DataResultSets(DataCommandResult result, IEnumerable[] resultSets)
	{
		_memoryResult = result;
		_memory = resultSets;
	}

	/// <summary>
	/// Result sets held in memory, for a test double of <see cref="IDataRepository{TData}"/>: each
	/// <see cref="ReadAsync{T}(CancellationToken)"/> gives back the next set's rows, each one already a <c>T</c> (the mapper of
	/// <see cref="ReadAsync{T}(Func{DbDataReader, T}, CancellationToken)"/> is not called), and <see cref="CompleteAsync"/>
	/// gives back <paramref name="result"/> once every set was read. A row that is not a <c>T</c> faults the read with
	/// <see cref="InvalidCastException"/>; a failure comes back as a faulted task, as it does for a command's result sets.
	/// </summary>
	/// <param name="result">The rows affected and the output parameters <see cref="CompleteAsync"/> gives back.</param>
	/// <param name="resultSets">The rows of each result set, in order.</param>
	/// <returns>The result sets.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="result"/>, <paramref name="resultSets"/> or one of the sets is
	/// <see langword="null"/>.</exception>
	public static DataResultSets FromMemory(DataCommandResult result, params IEnumerable[] resultSets)
	{
		ArgumentNullException.ThrowIfNull(result);
		ArgumentNullException.ThrowIfNull(resultSets);
		foreach (IEnumerable set in resultSets)
		{
			ArgumentNullException.ThrowIfNull(set, nameof(resultSets));
		}

		return new DataResultSets(result, [.. resultSets]);
	}

	/// <summary>Reads the next result set, each row mapped as <c>QueryRawAsync&lt;T&gt;</c> maps it.</summary>
	/// <typeparam name="T">The type of a row.</typeparam>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The rows of the result set.</returns>
	/// <exception cref="InvalidOperationException">No result set is left.</exception>
	/// <exception cref="ObjectDisposedException">The result sets are disposed or completed.</exception>
	public Task<IReadOnlyList<T>> ReadAsync<T>(CancellationToken cancellationToken = default) =>
		_memory is not null ? ReadMemory<T>(cancellationToken) : ReadSetAsync(_mapper!.CreateRowMapper<T>, cancellationToken);

	/// <summary>Reads the next result set, each row mapped by <paramref name="map"/>, which gets the reader on the row and must
	/// not keep it.</summary>
	/// <typeparam name="T">The type of a row.</typeparam>
	/// <param name="map">Maps the row the reader is on.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The rows of the result set.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="map"/> is <see langword="null"/>.</exception>
	/// <exception cref="InvalidOperationException">No result set is left.</exception>
	/// <exception cref="ObjectDisposedException">The result sets are disposed or completed.</exception>
	public Task<IReadOnlyList<T>> ReadAsync<T>(Func<DbDataReader, T> map, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(map);
		return _memory is not null ? ReadMemory<T>(cancellationToken) : ReadSetAsync(_ => map, cancellationToken);
	}

	/// <summary>Checks that every result set was read, closes the reader and gives back the rows affected and the output
	/// parameters.</summary>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The rows affected and the output parameters.</returns>
	/// <exception cref="InvalidOperationException">A result set with columns was not read.</exception>
	/// <exception cref="ObjectDisposedException">The result sets are disposed or completed.</exception>
	public Task<DataCommandResult> CompleteAsync(CancellationToken cancellationToken = default) =>
		_memory is not null ? CompleteMemory(cancellationToken) : CompleteReaderAsync(cancellationToken);

	private Task<DataCommandResult> CompleteMemory(CancellationToken cancellationToken)
	{
		if (cancellationToken.IsCancellationRequested)
		{
			return Task.FromCanceled<DataCommandResult>(cancellationToken);
		}

		if (_closed)
		{
			return Task.FromException<DataCommandResult>(new ObjectDisposedException(GetType().FullName));
		}

		if (_read < _memory!.Length)
		{
			return Task.FromException<DataCommandResult>(new InvalidOperationException(
				$"Result set {_read + 1} was not read: read it with ReadAsync, or its rows are lost."));
		}

		_closed = true;
		return Task.FromResult(_memoryResult!);
	}

	private async Task<DataCommandResult> CompleteReaderAsync(CancellationToken cancellationToken)
	{
		ObjectDisposedException.ThrowIf(_closed, this);

		bool unread;
		try
		{
			unread = await MoveToNextSetAsync(cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			await CloseAsync(exception).ConfigureAwait(false);
			throw;
		}

		// The caller's mistake, not the command's failure: the set stays current, to be read.
		if (unread)
		{
			throw new InvalidOperationException(
				$"Result set {_read + 1} was not read: read it with ReadAsync, or its rows are lost.");
		}

		DataCommandResult result;
		try
		{
			// RecordsAffected is final once the reader is closed, and stays readable after it.
			_readerClosed = true;
			await _reader!.DisposeAsync().ConfigureAwait(false);
			result = DataCommandResult.Read(_command!, _parameters, _reader.RecordsAffected);
		}
		catch (Exception exception)
		{
			await CloseAsync(exception).ConfigureAwait(false);
			throw;
		}

		await CloseAsync(failure: null).ConfigureAwait(false);
		return result;
	}

	/// <inheritdoc/>
	public ValueTask DisposeAsync()
	{
		if (_memory is not null)
		{
			_closed = true;
			return default;
		}

		return _closed ? default : CloseAsync(failure: null);
	}

	// The next in-memory set: its rows, each a T.
	// Failures come back as a faulted task, as the reader path's do.
	private Task<IReadOnlyList<T>> ReadMemory<T>(CancellationToken cancellationToken)
	{
		if (cancellationToken.IsCancellationRequested)
		{
			return Task.FromCanceled<IReadOnlyList<T>>(cancellationToken);
		}

		if (_closed)
		{
			return Task.FromException<IReadOnlyList<T>>(new ObjectDisposedException(GetType().FullName));
		}

		if (_read >= _memory!.Length)
		{
			return Task.FromException<IReadOnlyList<T>>(
				new InvalidOperationException($"The command returned {_read} result set(s): there is no result set {_read + 1}."));
		}

		List<T> rows = [];
		foreach (object? row in _memory[_read])
		{
			if (row is T typed)
			{
				rows.Add(typed);
			}
			else if (row is null && default(T) is null)
			{
				rows.Add(default!);
			}
			else
			{
				return Task.FromException<IReadOnlyList<T>>(new InvalidCastException(
					$"A row of result set {_read + 1} is {row?.GetType().FullName ?? "null"}, not {typeof(T).FullName}."));
			}
		}

		_read++;
		return Task.FromResult<IReadOnlyList<T>>(rows);
	}

	private async Task<IReadOnlyList<T>> ReadSetAsync<T>(Func<DbDataReader, Func<DbDataReader, T>> mapperFor, CancellationToken cancellationToken)
	{
		ObjectDisposedException.ThrowIf(_closed, this);
		bool found;
		try
		{
			found = await MoveToNextSetAsync(cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			await CloseAsync(exception).ConfigureAwait(false);
			throw;
		}

		if (!found)
		{
			throw new InvalidOperationException($"The command returned {_read} result set(s): there is no result set {_read + 1}.");
		}

		List<T> rows = [];
		try
		{
			Func<DbDataReader, T>? map = null;
			while (await _reader!.ReadAsync(cancellationToken).ConfigureAwait(false))
			{
				map ??= mapperFor(_reader);
				rows.Add(map(_reader));
			}
		}
		catch (Exception exception)
		{
			await CloseAsync(exception).ConfigureAwait(false);
			throw;
		}

		_onUnreadSet = false;
		_read++;
		return rows;
	}

	// The current set when it has not been read (the first one, or one CompleteAsync found), else the next one reached with
	// NextResult; sets without columns are skipped. Leaves the reader on the set found, unread.
	private async ValueTask<bool> MoveToNextSetAsync(CancellationToken cancellationToken)
	{
		bool has = _onUnreadSet || await _reader!.NextResultAsync(cancellationToken).ConfigureAwait(false);
		while (has && _reader!.FieldCount == 0)
		{
			has = await _reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
		}

		_onUnreadSet = has;
		return has;
	}

	// Closes once: the reader, the command, then the command's one observation — the failure that closed it, else a failure
	// of the closing itself (rethrown), else a success.
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "A failure while closing is reported to the observation, then rethrown unless an earlier failure is already being thrown.")]
	private async ValueTask CloseAsync(Exception? failure)
	{
		if (_closed)
		{
			return;
		}

		_closed = true;
		Exception? closing = null;
		try
		{
			if (!_readerClosed)
			{
				_readerClosed = true;
				await _reader!.DisposeAsync().ConfigureAwait(false);
			}
		}
		catch (Exception exception)
		{
			closing = exception;
		}

		// The command is released even when the reader failed to close; the first closing failure is the one reported.
		try
		{
			await _command!.DisposeAsync().ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			closing ??= exception;
		}

		await _end!(failure ?? closing).ConfigureAwait(false);
		if (failure is null && closing is not null)
		{
			Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(closing);
		}
	}
}
