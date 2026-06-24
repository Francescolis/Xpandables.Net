using System.Collections;
using System.Data.Common;

namespace System.Data.Tests;

public sealed class SqlQueryResultTests
{
    [Fact]
    public void Default_Should_Be_Empty()
    {
        var result = default(SqlQueryResult);
        Assert.Null(result.Sql);
        Assert.Null(result.Parameters);
    }

    [Fact]
    public void Empty_Static_Should_Return_Empty_Result()
    {
        var result = SqlQueryResult.Empty;
        Assert.Equal(string.Empty, result.Sql);
        Assert.Empty(result.Parameters);
    }

    [Fact]
    public void Constructor_Should_Set_Properties()
    {
        var parameters = new[] { new SqlParameter("p1", 42) };
        var result = new SqlQueryResult("SELECT * FROM Test", parameters);

        Assert.Equal("SELECT * FROM Test", result.Sql);
        Assert.Same(parameters, result.Parameters);
    }

    [Fact]
    public void ApplyParameters_Should_Add_Parameters_To_Command()
    {
        var parameters = new[]
        {
            new SqlParameter("p1", 42),
            new SqlParameter("p2", "hello"),
            new SqlParameter("p3", null)
        };
        var result = new SqlQueryResult("SELECT * FROM Test WHERE Id = @p1", parameters);
        using var command = new FakeDbCommand();

        result.ApplyParameters(command);

        Assert.Equal(3, command.Parameters.Count);
        Assert.Equal("p1", command.Parameters[0]!.ParameterName);
        Assert.Equal(42, command.Parameters[0]!.Value);
        Assert.Equal("p2", command.Parameters[1]!.ParameterName);
        Assert.Equal("hello", command.Parameters[1]!.Value);
        Assert.Equal("p3", command.Parameters[2]!.ParameterName);
        Assert.Equal(DBNull.Value, command.Parameters[2]!.Value);
    }

    [Fact]
    public void ApplyParameters_Should_Throw_For_Null_Command()
    {
        var result = SqlQueryResult.Empty;
        Assert.Throws<ArgumentNullException>(() => result.ApplyParameters(null!));
    }

    [Fact]
    public void SqlParameter_Should_Store_Name_And_Value()
    {
        var param = new SqlParameter("myParam", 123);
        Assert.Equal("myParam", param.Name);
        Assert.Equal(123, param.Value);
    }

    [Fact]
    public void SqlParameter_Should_Be_ReadonlyRecordStruct()
    {
        var param1 = new SqlParameter("a", 1);
        var param2 = new SqlParameter("a", 1);
        Assert.Equal(param1, param2);
        Assert.Equal(param1.GetHashCode(), param2.GetHashCode());
    }
}

internal sealed class FakeDbCommand : DbCommand
{
    private readonly List<DbParameter> _parameters = [];

    public override string CommandText { get; set; } = string.Empty;
    public override int CommandTimeout { get; set; }
    public override CommandType CommandType { get; set; }
    public override UpdateRowSource UpdatedRowSource { get; set; }
    protected override DbConnection? DbConnection { get; set; }
    protected override DbTransaction? DbTransaction { get; set; }
    public override bool DesignTimeVisible { get; set; }

    public DbParameterCollection _parameterCollection => new FakeDbParameterCollection(_parameters);
    protected override DbParameterCollection DbParameterCollection => _parameterCollection;

    public override void Cancel() { }
    public override int ExecuteNonQuery() => 0;
    public override object? ExecuteScalar() => null;
    public override void Prepare() { }

    protected override DbParameter CreateDbParameter() => new FakeDbParameter();
    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new NotSupportedException();
}

internal sealed class FakeDbParameter : DbParameter
{
    public override string? ParameterName { get; set; }
    public override object? Value { get; set; }
    public override DbType DbType { get; set; }
    public override ParameterDirection Direction { get; set; }
    public override bool IsNullable { get; set; }
    public override string? SourceColumn { get; set; }
    public override bool SourceColumnNullMapping { get; set; }
    public override int Size { get; set; }
    public override DataRowVersion SourceVersion { get; set; }
    public override void ResetDbType() { }
}

internal sealed class FakeDbParameterCollection : DbParameterCollection
{
    private readonly List<DbParameter> _list;
    public FakeDbParameterCollection(List<DbParameter> list) => _list = list;
    public override int Count => _list.Count;
    public override object? SyncRoot => throw new NotSupportedException();
    public override int Add(object? value) { _list.Add((DbParameter)value!); return _list.Count - 1; }
    public override void AddRange(Array values) { foreach (var v in values) _list.Add((DbParameter)v); }
    public override void Clear() => _list.Clear();
    public override bool Contains(object? value) => _list.Contains((DbParameter)value!);
    public override bool Contains(string value) => _list.Exists(p => p.ParameterName == value);
    public override void CopyTo(Array array, int index) => throw new NotSupportedException();
    public override IEnumerator GetEnumerator() => _list.GetEnumerator();
    public override int IndexOf(object? value) => _list.IndexOf((DbParameter)value!);
    public override int IndexOf(string parameterName) => _list.FindIndex(p => p.ParameterName == parameterName);
    public override void Insert(int index, object? value) => _list.Insert(index, (DbParameter)value!);
    public override void Remove(object? value) => _list.Remove((DbParameter)value!);
    public override void RemoveAt(int index) => _list.RemoveAt(index);
    public override void RemoveAt(string parameterName) => _list.RemoveAll(p => p.ParameterName == parameterName);
    protected override DbParameter GetParameter(int index) => _list[index];
    protected override DbParameter GetParameter(string parameterName) => _list.Find(p => p.ParameterName == parameterName)!;
    protected override void SetParameter(int index, DbParameter value) => _list[index] = value;
    protected override void SetParameter(string parameterName, DbParameter value)
    {
        int i = _list.FindIndex(p => p.ParameterName == parameterName);
        if (i >= 0) _list[i] = value;
    }
}
