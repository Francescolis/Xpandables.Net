using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;
using System.Diagnostics;
using System.Reflection;
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>An interceptor observes commands; it never changes their outcome.</summary>
public sealed class DataRepositoryInterceptionTests
{
	private sealed class ThrowingOnExecuted(string marker) : DataCommandInterceptor
	{
		public int Failures { get; private set; }

		public override ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default) =>
			throw new InvalidOperationException(marker);

		public override ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default)
		{
			Failures++;
			return ValueTask.CompletedTask;
		}
	}

	private sealed class FailureToken : DataCommandInterceptor
	{
		public CancellationToken? Token { get; private set; }

		public override ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default)
		{
			Token = cancellationToken;
			return ValueTask.CompletedTask;
		}
	}

	private sealed class CapturingListener(string marker) : TraceListener
	{
		public StringBuilder Captured { get; } = new();

		public override void Write(string? message) => Capture(message);

		public override void WriteLine(string? message) => Capture(message);

		private void Capture(string? message)
		{
			if (message?.Contains(marker, StringComparison.Ordinal) == true)
			{
				lock (Captured)
				{
					Captured.Append(message);
				}
			}
		}
	}

	[Fact]
	public async Task ThrowingExecutedInterceptor_DoesNotFailTheCommand()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)");
		string marker = Guid.NewGuid().ToString("N");
		var interceptor = new ThrowingOnExecuted(marker);
		using var listener = new CapturingListener(marker);
		Trace.Listeners.Add(listener);
		try
		{
			int inserted = await db.Repository<Note>(interceptor).InsertAsync(new Note { Id = 1, Text = "kept" });

			Assert.Equal(1, inserted);
			Assert.Equal(1L, await db.ScalarAsync("SELECT COUNT(*) FROM Notes"));
			Assert.Equal(0, interceptor.Failures);
			Assert.Contains(marker, listener.Captured.ToString(), StringComparison.Ordinal);
		}
		finally
		{
			Trace.Listeners.Remove(listener);
		}
	}

	[Fact]
	public async Task ThrowingExecutedInterceptor_DisposesTheReader()
	{
		var connection = new FakeRepoConnection();
		using var table = new DataTable();
		table.Columns.Add("Id", typeof(int));
		table.Columns.Add("Name", typeof(string));
		table.Rows.Add(1, "one");
		DataTableReader reader = table.CreateDataReader();
		connection.SetNextReader(reader);
		using var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);
		var repository = new DataRepository<RepoEntity>(scope, new DataSqlServiceAccessor(new MsDataSqlBuilder(), new DataSqlMapper()), new ThrowingOnExecuted("x"));

		List<RepoEntity> rows = await repository.QueryAsync(DataQuery.For<RepoEntity>().Build()).ToListAsync();

		Assert.Single(rows);
		Assert.True(reader.IsClosed);
	}

	[Fact]
	public async Task FailureCallback_GetsNoneToken()
	{
		var connection = new FakeRepoConnection();
		connection.SetNextFailure(new InvalidOperationException("boom"));
		using var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);
		var interceptor = new FailureToken();
		var repository = new DataRepository<RepoEntity>(scope, new DataSqlServiceAccessor(new MsDataSqlBuilder(), new DataSqlMapper()), interceptor);
		using var cancellation = new CancellationTokenSource();

		await Assert.ThrowsAsync<InvalidOperationException>(() => repository.ExecuteAsync("DELETE FROM X", cancellationToken: cancellation.Token));

		Assert.Equal(CancellationToken.None, interceptor.Token);
	}

	[Fact]
	public async Task LoggingInterceptor_WritesReadableText()
	{
		var provider = new CapturingLoggerProvider();
		using var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(provider));
		var interceptor = new DataLoggingCommandInterceptor(factory, Options.Create(new DataCommandInterceptorOptions()));
		var context = new DataCommandContext("SELECT 1", [], DataCommandOperationType.Reader, "Note");

		await interceptor.CommandExecutingAsync(context);
		await interceptor.CommandExecutedAsync(context, TimeSpan.FromMilliseconds(3), 1);

		string log = string.Join("\n", provider.Messages);
		Assert.DoesNotContain('�', log);
		Assert.Contains(" - ", log, StringComparison.Ordinal);
	}

	[Fact]
	public async Task LoggingInterceptor_NamesAProcedure()
	{
		var provider = new CapturingLoggerProvider();
		using var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(provider));
		var interceptor = new DataLoggingCommandInterceptor(factory, Options.Create(new DataCommandInterceptorOptions()));
		var context = new DataCommandContext("dbo.GetOrders", [], DataCommandOperationType.Reader, "Order", CommandType.StoredProcedure);

		await interceptor.CommandExecutingAsync(context);
		await interceptor.CommandExecutedAsync(context, TimeSpan.FromMilliseconds(3), 1);

		Assert.Equal(2, provider.Messages.Count);
		Assert.All(provider.Messages, message => Assert.Contains("StoredProcedure dbo.GetOrders", message, StringComparison.Ordinal));
	}

	[Fact]
	public async Task LoggingInterceptor_NamesAProcedure_WhenSlowOrFailed()
	{
		var provider = new CapturingLoggerProvider();
		using var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(provider));
		var options = new DataCommandInterceptorOptions { SlowCommandThreshold = TimeSpan.FromMilliseconds(1) };
		var interceptor = new DataLoggingCommandInterceptor(factory, Options.Create(options));
		var context = new DataCommandContext("dbo.GetOrders", [], DataCommandOperationType.Reader, "Order", CommandType.StoredProcedure);

		await interceptor.CommandExecutedAsync(context, TimeSpan.FromMilliseconds(50), 1);
		await interceptor.CommandFailedAsync(context, TimeSpan.FromMilliseconds(5), new InvalidOperationException("boom"));

		Assert.Equal(2, provider.Messages.Count);
		Assert.StartsWith("Slow command", provider.Messages[0], StringComparison.Ordinal);
		Assert.All(provider.Messages, message => Assert.Contains("StoredProcedure dbo.GetOrders", message, StringComparison.Ordinal));
	}

	[Fact]
	public async Task LoggingInterceptor_LogsNothing_WhenLevelsAreDisabled()
	{
		var provider = new CapturingLoggerProvider();
		using var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.None).AddProvider(provider));
		var options = new DataCommandInterceptorOptions { SlowCommandThreshold = TimeSpan.FromMilliseconds(1) };
		var interceptor = new DataLoggingCommandInterceptor(factory, Options.Create(options));
		var context = new DataCommandContext("dbo.GetOrders", [], DataCommandOperationType.Reader, "Order", CommandType.StoredProcedure);

		await interceptor.CommandExecutingAsync(context);
		await interceptor.CommandExecutedAsync(context, TimeSpan.FromMilliseconds(50), 1);
		await interceptor.CommandExecutedAsync(context, TimeSpan.Zero, 1);
		await interceptor.CommandFailedAsync(context, TimeSpan.Zero, new InvalidOperationException("boom"));

		Assert.Empty(provider.Messages);
	}

	[Fact]
	public void SourceFiles_AreValidUtf8()
	{
		string testsDir = typeof(DataRepositoryInterceptionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
			.Single(attribute => attribute.Key == "DataTestsSourceDir").Value!;
		string libraryDir = Path.Combine(testsDir, "..", "System.Data");
		var strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

		Assert.All(Directory.EnumerateFiles(libraryDir, "*.cs", SearchOption.AllDirectories)
			.Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)),
			path => strict.GetString(File.ReadAllBytes(path)));
	}

	private sealed class CapturingLoggerProvider : ILoggerProvider
	{
		public List<string> Messages { get; } = [];

		public ILogger CreateLogger(string categoryName) => new CapturingLogger(Messages);

		public void Dispose() { }

		private sealed class CapturingLogger(List<string> messages) : ILogger
		{
			public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

			public bool IsEnabled(LogLevel logLevel) => true;

			public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
				messages.Add(formatter(state, exception));
		}
	}
}

[Table("Notes")]
[DataRecord]
public sealed class Note
{
	public int Id { get; set; }

	public string Text { get; set; } = "";
}
