using System.Data.Common;

namespace Microsoft.Data.SqlClient;

/// <summary>
/// Stands in for the SQL Server provider's exception — same full name, same public <c>Number</c> — so that
/// its classification can be tested without the provider or a server.
/// </summary>
internal sealed class SqlException(int number) : DbException($"SQL Server error {number}")
{
	public int Number { get; } = number;
}
