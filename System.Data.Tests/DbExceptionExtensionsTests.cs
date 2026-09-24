using System.Data.Common;

namespace System.Data.Tests;

/// <summary>
/// Recognising a statement that can simply be run again. Microsoft.Data.SqlClient reports neither
/// <see cref="DbException.IsTransient"/> nor a SQLSTATE, so a SQL Server deadlock victim is only
/// recognisable by its error number.
/// </summary>
public sealed class DbExceptionExtensionsTests
{
	[Theory]
	[InlineData("40001")]
	[InlineData("40P01")]
	public void A_Serialization_Failure_Or_A_Deadlock_Should_Be_Transient(string sqlState) =>
		Assert.True(new ProviderException(sqlState: sqlState).IsTransientFailure());

	[Fact]
	public void A_Failure_The_Provider_Marks_Transient_Should_Be_Transient() =>
		Assert.True(new ProviderException(isTransient: true).IsTransientFailure());

	[Fact]
	public void A_Unique_Violation_Should_Not_Be_Transient() =>
		Assert.False(new ProviderException(sqlState: "23505").IsTransientFailure());

	[Theory]
	[InlineData(1205, true)]
	[InlineData(2627, false)]
	public void A_Sql_Server_Error_Should_Be_Classified_By_Its_Number(int number, bool transient) =>
		Assert.Equal(transient, new Microsoft.Data.SqlClient.SqlException(number).IsTransientFailure());

	private sealed class ProviderException(string? sqlState = null, bool isTransient = false) : DbException("failure")
	{
		public override string? SqlState => sqlState;

		public override bool IsTransient => isTransient;
	}
}
