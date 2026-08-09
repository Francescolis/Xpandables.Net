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
using System.Diagnostics.CodeAnalysis;

namespace System.Data.Tests;

/// <summary>
/// Covers concurrent <see cref="DataConnectionScope.EnsureOpenAsync"/> callers.
/// </summary>
/// <remarks>
/// The unsynchronised fast path lets two callers observe a closed connection and both queue on the open lock.
/// Without a re-check inside the lock, the second caller invoked <c>OpenAsync</c> on a connection the first had
/// just opened. Real ADO.NET providers throw <see cref="InvalidOperationException"/> for that, which the shipped
/// <c>FakeConnection</c> test double does not model — hence the strict double here.
/// </remarks>
public sealed class DataConnectionScopeOpenRaceTests
{
    [Fact]
    public async Task EnsureOpenAsync_TwoCallersRacingOnAClosedConnection_OpensExactlyOnce()
    {
        using var connection = new StrictConnection();
        using var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);

        // The first caller is held inside OpenAsync so the second is guaranteed to have passed the
        // fast path (and be waiting on the open lock) before the connection becomes Open.
        Task first = scope.EnsureOpenAsync().AsTask();
        await connection.OpeningStarted.Task;

        Task second = scope.EnsureOpenAsync().AsTask();
        await Task.Delay(50);

        connection.ReleaseOpen();

        await Task.WhenAll(first, second);

        Assert.Equal(1, connection.OpenCount);
        Assert.Equal(ConnectionState.Open, connection.State);
    }

    [Fact]
    public async Task EnsureOpenAsync_ManyConcurrentCallers_OpensExactlyOnce()
    {
        using var connection = new StrictConnection();
        using var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);

        Task[] callers = [.. Enumerable.Range(0, 32).Select(_ => Task.Run(async () =>
            await scope.EnsureOpenAsync().ConfigureAwait(false)))];

        await connection.OpeningStarted.Task;
        await Task.Delay(50);
        connection.ReleaseOpen();

        await Task.WhenAll(callers);

        Assert.Equal(1, connection.OpenCount);
    }

    [Fact]
    public async Task EnsureOpenAsync_AlreadyOpen_DoesNotReopen()
    {
        using var connection = new StrictConnection();
        connection.ReleaseOpen();
        connection.Open();

        using var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);

        await scope.EnsureOpenAsync();

        Assert.Equal(1, connection.OpenCount);
    }

    [Fact]
    public void EnsureOpen_Synchronous_ConcurrentCallers_OpensExactlyOnce()
    {
        using var connection = new StrictConnection();
        connection.ReleaseOpen();
        using var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);

        using var barrier = new Barrier(8);

        Parallel.For(0, 8, _ =>
        {
            barrier.SignalAndWait();
            scope.EnsureOpen();
        });

        Assert.Equal(1, connection.OpenCount);
    }
}

/// <summary>
/// A connection that behaves like a real provider: opening an already-open connection is an error.
/// </summary>
internal sealed class StrictConnection : DbConnection
{
    private readonly TaskCompletionSource _openGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ConnectionState _state;
    private int _openCount;

    public TaskCompletionSource OpeningStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int OpenCount => Volatile.Read(ref _openCount);

    public void ReleaseOpen() => _openGate.TrySetResult();

    [AllowNull]
    public override string ConnectionString { get; set; } = "Data Source=:memory:";
    public override string Database => "test";
    public override string DataSource => ":memory:";
    public override string ServerVersion => "1.0";
    public override ConnectionState State => _state;

    public override void Open()
    {
        ThrowIfAlreadyOpen();
        _ = Interlocked.Increment(ref _openCount);
        _state = ConnectionState.Open;
    }

    public override async Task OpenAsync(CancellationToken cancellationToken)
    {
        ThrowIfAlreadyOpen();

        _ = OpeningStarted.TrySetResult();
        await _openGate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);

        ThrowIfAlreadyOpen();
        _ = Interlocked.Increment(ref _openCount);
        _state = ConnectionState.Open;
    }

    private void ThrowIfAlreadyOpen()
    {
        if (_state is ConnectionState.Open)
        {
            throw new InvalidOperationException(
                "The connection was not closed. The connection's current state is Open.");
        }
    }

    public override void Close() => _state = ConnectionState.Closed;
    public override void ChangeDatabase(string databaseName) { }
    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();
    protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
}
