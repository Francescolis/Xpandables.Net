using System.Collections;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace System.Data.Tests;

/// <summary>
/// Covers the binder's handling of set-valued parameters; a table-valued parameter is configured on the provider's
/// parameter by the application's <see cref="SqlParameter.ConfigureTableValued"/>.
/// </summary>
public sealed class SqlParameterBinderCollectionTests
{
	/// <summary>What an application does for SqlClient, on the fake structured parameter.</summary>
	private static void StructuredBinder(DbParameter parameter, string typeName)
	{
		var structured = (StructuredFakeParameter)parameter;
		structured.TypeName = typeName;
		structured.SqlDbType = SqlDbType.Structured;
	}

	private static DbParameter BindSingle(DbCommand command, SqlParameter parameter, SqlDialect dialect)
	{
		new SqlQueryResult("SELECT 1", [parameter]).ApplyParameters(command, dialect);
		return command.Parameters[0];
	}

	[Fact]
	public void TableValued_CallsItsBinder_WithTheTypeName_AfterTheValue()
	{
		using var command = new FakeDbCommand();
		string? seen = null;
		object? valueWhenCalled = null;
		var parameter = new SqlParameter
		{
			Name = "p0",
			Kind = SqlParameterKind.TableValued,
			TypeName = "dbo.IntList",
			ElementType = typeof(int),
			Values = [1, 2],
			ConfigureTableValued = (dbParameter, typeName) => (seen, valueWhenCalled) = (typeName, dbParameter.Value),
		};

		_ = BindSingle(command, parameter, SqlDialect.SqlServer);

		Assert.Equal("dbo.IntList", seen);
		Assert.IsType<DataTable>(valueWhenCalled);
	}

	[Fact]
	public void TableValued_Should_Set_Structured_Type_And_Type_Name()
	{
		using var command = new StructuredFakeCommand();
		var parameter = new SqlParameter
		{
			Name = "p0",
			Kind = SqlParameterKind.TableValued,
			TypeName = "dbo.IntList",
			ElementType = typeof(int),
			Values = [1, 2, 3],
			ConfigureTableValued = StructuredBinder,
		};

		var bound = (StructuredFakeParameter)BindSingle(command, parameter, SqlDialect.SqlServer);

		Assert.Equal(SqlDbType.Structured, bound.SqlDbType);
		Assert.Equal("dbo.IntList", bound.TypeName);
	}

	[Fact]
	public void TableValued_Should_Build_Single_Column_Table_Of_Unwrapped_Type()
	{
		using var command = new StructuredFakeCommand();
		var parameter = new SqlParameter
		{
			Name = "p0",
			Kind = SqlParameterKind.TableValued,
			TypeName = "dbo.IntList",
			ElementType = typeof(int),
			Values = [1, 2, 3],
			ConfigureTableValued = StructuredBinder,
		};

		DbParameter bound = BindSingle(command, parameter, SqlDialect.SqlServer);

		var table = Assert.IsType<DataTable>(bound.Value);
		_ = Assert.Single(table.Columns);
		Assert.Equal(typeof(int), table.Columns[0].DataType);
		Assert.Equal(3, table.Rows.Count);
		Assert.Equal(2, table.Rows[1][0]);
	}

	[Fact]
	public void TableValued_Should_Unwrap_Enum_Values_To_Underlying_Type()
	{
		using var command = new StructuredFakeCommand();
		var parameter = new SqlParameter
		{
			Name = "p0",
			Kind = SqlParameterKind.TableValued,
			TypeName = "dbo.IntList",
			ElementType = typeof(TestPermissions),
			Values = [TestPermissions.Read, TestPermissions.Write],
			ConfigureTableValued = StructuredBinder,
		};

		DbParameter bound = BindSingle(command, parameter, SqlDialect.SqlServer);

		// A DataColumn typed as the enum would reject the unwrapped integer rows.
		var table = Assert.IsType<DataTable>(bound.Value);
		Assert.Equal(typeof(int), table.Columns[0].DataType);
		Assert.Equal(1, table.Rows[0][0]);
	}

	[Fact]
	public void TableValued_Should_Represent_Nulls_As_DbNull()
	{
		using var command = new StructuredFakeCommand();
		var parameter = new SqlParameter
		{
			Name = "p0",
			Kind = SqlParameterKind.TableValued,
			TypeName = "dbo.IntList",
			ElementType = typeof(int),
			Values = [1, null, 3],
			ConfigureTableValued = StructuredBinder,
		};

		DbParameter bound = BindSingle(command, parameter, SqlDialect.SqlServer);

		var table = Assert.IsType<DataTable>(bound.Value);
		Assert.Equal(DBNull.Value, table.Rows[1][0]);
	}

	[Fact]
	public void TableValued_Should_Not_Assign_DbType()
	{
		using var command = new StructuredFakeCommand();
		var parameter = new SqlParameter
		{
			Name = "p0",
			Kind = SqlParameterKind.TableValued,
			TypeName = "dbo.IntList",
			ElementType = typeof(int),
			Values = [1, 2],
			ConfigureTableValued = StructuredBinder,
		};

		var bound = (StructuredFakeParameter)BindSingle(command, parameter, SqlDialect.SqlServer);

		// SqlClient's DbType setter rewrites the metatype and would clobber Structured.
		Assert.False(bound.DbTypeWasSet);
	}

	[Fact]
	public void TableValued_Should_Throw_Without_Its_Binder()
	{
		using var command = new FakeDbCommand();
		var parameter = new SqlParameter
		{
			Name = "p0",
			Kind = SqlParameterKind.TableValued,
			TypeName = "dbo.IntList",
			ElementType = typeof(int),
			Values = [1, 2]
		};

		NotSupportedException exception = Assert.Throws<NotSupportedException>(
			() => BindSingle(command, parameter, SqlDialect.SqlServer));

		Assert.Contains(nameof(DataSqlBuilderOptions.ConfigureTableValuedParameter), exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void TableValued_Without_TypeName_Should_Throw()
	{
		using var command = new StructuredFakeCommand();
		var parameter = new SqlParameter
		{
			Name = "p0",
			Kind = SqlParameterKind.TableValued,
			ElementType = typeof(int),
			Values = [1, 2]
		};

		_ = Assert.Throws<InvalidOperationException>(
			() => BindSingle(command, parameter, SqlDialect.SqlServer));
	}

	[Fact]
	public void Array_Should_Bind_A_Typed_Clr_Array()
	{
		using var command = new FakeDbCommand();
		var parameter = new SqlParameter
		{
			Name = "p0",
			Kind = SqlParameterKind.Array,
			ElementType = typeof(int),
			Values = [1, 2, 3]
		};

		DbParameter bound = BindSingle(command, parameter, SqlDialect.PostgreSql);

		int[] array = Assert.IsType<int[]>(bound.Value);
		Assert.Equal([1, 2, 3], array);
	}

	[Fact]
	public void Array_Of_Strings_Should_Bind_A_String_Array()
	{
		using var command = new FakeDbCommand();
		var parameter = new SqlParameter
		{
			Name = "p0",
			Kind = SqlParameterKind.Array,
			ElementType = typeof(string),
			Values = ["a", "b"]
		};

		DbParameter bound = BindSingle(command, parameter, SqlDialect.PostgreSql);

		_ = Assert.IsType<string[]>(bound.Value);
	}

	/// <summary>
	/// Every element type ADO.NET admits must produce its own strongly-typed array.
	/// </summary>
	/// <remarks>
	/// The binder builds these arrays from a static <c>typeof</c> chain rather than
	/// <c>Array.CreateInstance</c>, because the reflective call needs the runtime to hold <c>T[]</c>
	/// metadata and NativeAOT only guarantees that for statically reachable array types — so it would
	/// throw at run time, on a path whose callers get no build-time warning. This test pins the chain to
	/// the set <c>IsAdoNetCompatible</c> accepts; a type admitted there but missing from the chain is the
	/// regression it is meant to catch.
	/// </remarks>
	[Theory]
	[InlineData(typeof(byte), typeof(byte[]))]
	[InlineData(typeof(sbyte), typeof(sbyte[]))]
	[InlineData(typeof(char), typeof(char[]))]
	[InlineData(typeof(float), typeof(float[]))]
	[InlineData(typeof(uint), typeof(uint[]))]
	[InlineData(typeof(ulong), typeof(ulong[]))]
	[InlineData(typeof(ushort), typeof(ushort[]))]
	[InlineData(typeof(long), typeof(long[]))]
	[InlineData(typeof(short), typeof(short[]))]
	[InlineData(typeof(double), typeof(double[]))]
	[InlineData(typeof(decimal), typeof(decimal[]))]
	[InlineData(typeof(bool), typeof(bool[]))]
	[InlineData(typeof(Guid), typeof(Guid[]))]
	[InlineData(typeof(DateTime), typeof(DateTime[]))]
	[InlineData(typeof(DateTimeOffset), typeof(DateTimeOffset[]))]
	[InlineData(typeof(TimeSpan), typeof(TimeSpan[]))]
	public void Array_Should_Bind_Every_AdoNet_Element_Type(Type elementType, Type expectedArrayType)
	{
		using var command = new FakeDbCommand();
		var parameter = new SqlParameter
		{
			Name = "p0",
			Kind = SqlParameterKind.Array,
			ElementType = elementType,
			Values = [SampleValue(elementType)]
		};

		DbParameter bound = BindSingle(command, parameter, SqlDialect.PostgreSql);

		Assert.IsType(expectedArrayType, bound.Value);
	}

	[Fact]
	public void Array_Of_Byte_Arrays_Should_Bind_A_Jagged_Byte_Array()
	{
		using var command = new FakeDbCommand();
		var parameter = new SqlParameter
		{
			Name = "p0",
			Kind = SqlParameterKind.Array,
			ElementType = typeof(byte[]),
			Values = [new byte[] { 1, 2 }, new byte[] { 3 }]
		};

		DbParameter bound = BindSingle(command, parameter, SqlDialect.PostgreSql);

		byte[][] array = Assert.IsType<byte[][]>(bound.Value);
		Assert.Equal([1, 2], array[0]);
	}

	/// <summary>
	/// A type outside the supported set is rejected with a message naming it, rather than reaching a
	/// reflective array construction that would fail only under AOT and only at run time.
	/// </summary>
	[Fact]
	public void Array_Of_Unsupported_Element_Type_Should_Throw_Naming_The_Type()
	{
		using var command = new FakeDbCommand();
		var parameter = new SqlParameter
		{
			Name = "p0",
			Kind = SqlParameterKind.Array,
			ElementType = typeof(Uri),
			Values = [new Uri("https://example.test")]
		};

		NotSupportedException exception = Assert.Throws<NotSupportedException>(
			() => BindSingle(command, parameter, SqlDialect.PostgreSql));

		Assert.Contains("Uri", exception.Message, StringComparison.Ordinal);
	}

	private static object SampleValue(Type elementType) =>
		elementType == typeof(byte) ? (byte)1
		: elementType == typeof(sbyte) ? (sbyte)1
		: elementType == typeof(char) ? 'a'
		: elementType == typeof(float) ? 1f
		: elementType == typeof(uint) ? 1u
		: elementType == typeof(ulong) ? 1ul
		: elementType == typeof(ushort) ? (ushort)1
		: elementType == typeof(long) ? 1L
		: elementType == typeof(short) ? (short)1
		: elementType == typeof(double) ? 1d
		: elementType == typeof(decimal) ? 1m
		: elementType == typeof(bool) ? true
		: elementType == typeof(Guid) ? Guid.NewGuid()
		: elementType == typeof(DateTime) ? new DateTime(2026, 8, 17, 0, 0, 0, DateTimeKind.Utc)
		: elementType == typeof(DateTimeOffset) ? DateTimeOffset.UnixEpoch
		: elementType == typeof(TimeSpan) ? TimeSpan.FromMinutes(1)
		: throw new ArgumentOutOfRangeException(nameof(elementType), elementType, "No sample value.");

	[Fact]
	public void Array_Should_Not_Assign_DbType()
	{
		using var command = new StructuredFakeCommand();
		var parameter = new SqlParameter
		{
			Name = "p0",
			Kind = SqlParameterKind.Array,
			ElementType = typeof(int),
			Values = [1, 2]
		};

		var bound = (StructuredFakeParameter)BindSingle(command, parameter, SqlDialect.PostgreSql);

		// Forcing DbType.Object here would defeat Npgsql's array inference.
		Assert.False(bound.DbTypeWasSet);
	}

	[Fact]
	public void Collection_Parameter_Without_Values_Should_Throw()
	{
		using var command = new FakeDbCommand();
		var parameter = new SqlParameter { Name = "p0", Kind = SqlParameterKind.Array, ElementType = typeof(int) };

		_ = Assert.Throws<InvalidOperationException>(
			() => BindSingle(command, parameter, SqlDialect.PostgreSql));
	}

	[Fact]
	public void All_Null_Values_Without_ElementType_Should_Throw()
	{
		using var command = new FakeDbCommand();
		var parameter = new SqlParameter
		{
			Name = "p0",
			Kind = SqlParameterKind.Array,
			Values = [null, null]
		};

		_ = Assert.Throws<NotSupportedException>(
			() => BindSingle(command, parameter, SqlDialect.PostgreSql));
	}

	[Fact]
	public void Scalar_Parameter_Should_Still_Assign_DbType()
	{
		using var command = new StructuredFakeCommand();
		var parameter = new SqlParameter { Name = "p0", Value = 42 };

		var bound = (StructuredFakeParameter)BindSingle(command, parameter, SqlDialect.SqlServer);

		Assert.True(bound.DbTypeWasSet);
		Assert.Equal(42, bound.Value);
	}

	[Fact]
	public void Default_SqlParameter_Kind_Should_Be_Scalar()
	{
		var parameter = default(SqlParameter);

		// SqlParameter is a struct, so `default` bypasses the property initializer: Scalar must be 0.
		Assert.Equal(SqlParameterKind.Scalar, parameter.Kind);
	}
}

/// <summary>
/// A command whose parameters mimic a provider that supports table-valued parameters.
/// </summary>
internal sealed class StructuredFakeCommand : DbCommand
{
	private readonly List<DbParameter> _parameters = [];

	[AllowNull]
	public override string CommandText { get; set; } = string.Empty;
	public override int CommandTimeout { get; set; }
	public override CommandType CommandType { get; set; }
	public override UpdateRowSource UpdatedRowSource { get; set; }
	protected override DbConnection? DbConnection { get; set; }
	protected override DbTransaction? DbTransaction { get; set; }
	public override bool DesignTimeVisible { get; set; }

	protected override DbParameterCollection DbParameterCollection => new FakeDbParameterCollection(_parameters);

	public override void Cancel() { }
	public override int ExecuteNonQuery() => 0;
	public override object? ExecuteScalar() => null;
	public override void Prepare() { }

	protected override DbParameter CreateDbParameter() => new StructuredFakeParameter();
	protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new NotSupportedException();
}

/// <summary>
/// A parameter exposing the same <c>SqlDbType</c> and <c>TypeName</c> surface the binder reflects over
/// on <c>Microsoft.Data.SqlClient.SqlParameter</c>.
/// </summary>
internal sealed class StructuredFakeParameter : DbParameter
{
	private DbType _dbType;

	[AllowNull]
	public override string ParameterName { get; set; }
	public override object? Value { get; set; }
	public override ParameterDirection Direction { get; set; }
	public override bool IsNullable { get; set; }
	[AllowNull]
	public override string SourceColumn { get; set; }
	public override bool SourceColumnNullMapping { get; set; }
	public override int Size { get; set; }
	public override DataRowVersion SourceVersion { get; set; }

	public bool DbTypeWasSet { get; private set; }

	public override DbType DbType
	{
		get => _dbType;
		set
		{
			_dbType = value;
			DbTypeWasSet = true;
		}
	}

	public SqlDbType SqlDbType { get; set; }

	public string? TypeName { get; set; }

	public override void ResetDbType() { }
}
