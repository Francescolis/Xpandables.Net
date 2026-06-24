using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;

namespace System.Data.Tests;

public sealed class DataSqlMapperTests
{
    private readonly DataSqlMapper _mapper = new();

    [Fact]
    public void MapToResult_Should_Map_Scalar_Type()
    {
        using var reader = CreateReader(new[] { "Value" }, new object[] { 42 });

        reader.Read();
        int result = _mapper.MapToResult<int>(reader);

        Assert.Equal(42, result);
    }

    [Fact]
    public void MapToResult_Should_Map_String()
    {
        using var reader = CreateReader(new[] { "Name" }, new object[] { "Hello" });

        reader.Read();
        string? result = _mapper.MapToResult<string>(reader);

        Assert.Equal("Hello", result);
    }

    [Fact]
    public void MapToResult_Should_Map_To_Class_By_Property()
    {
        using var reader = CreateReader(new[] { "Id", "Name" }, new object[] { 1, "Test" });

        reader.Read();
        var result = _mapper.MapToResult<MapEntity>(reader);

        Assert.NotNull(result);
        Assert.Equal(1, result.Id);
        Assert.Equal("Test", result.Name);
    }

    [Fact]
    public void MapToResult_Should_Map_To_Record()
    {
        using var reader = CreateReader(new[] { "Id", "Name" }, new object[] { 100, "Record" });

        reader.Read();
        var result = _mapper.MapToResult<MapRecord>(reader);

        Assert.Equal(100, result.Id);
        Assert.Equal("Record", result.Name);
    }

    [Fact]
    public void MapToResult_Should_Map_To_Record_With_ColumnAttribute()
    {
        using var reader = CreateReader(new[] { "user_id", "full_name" }, new object[] { 42, "John" });

        reader.Read();
        var result = _mapper.MapToResult<ColumnAttributedEntity>(reader);

        Assert.Equal(42, result.UserId);
        Assert.Equal("John", result.FullName);
    }

    [Fact]
    public void MapToResult_Should_Handle_Null_Values()
    {
        using var reader = CreateReader(new[] { "Id", "Name" }, new object[] { DBNull.Value, DBNull.Value });

        reader.Read();
        var result = _mapper.MapToResult<MapEntity>(reader);

        Assert.NotNull(result);
        Assert.Equal(0, result.Id);
        Assert.Null(result.Name);
    }

    [Fact]
    public void MapToResult_With_Specification_Identity_Should_Map_Entity()
    {
        using var reader = CreateReader(new[] { "Id", "Name" }, new object[] { 10, "Spec" });
        var spec = DataSpecification.For<MapEntity>().Build();

        reader.Read();
        var result = _mapper.MapToResult(spec, reader);

        Assert.NotNull(result);
        Assert.Equal(10, result.Id);
        Assert.Equal("Spec", result.Name);
    }

    [Fact]
    public void MapToResult_With_Projection_Should_Apply_Client_Selector()
    {
        using var reader = CreateReader(new[] { "EntityId", "EntityName" }, new object[] { 5, "Project" });
        var spec = DataSpecification.For<MapEntity>()
            .Select(e => new Projection { EntityId = e.Id, EntityName = e.Name });

        reader.Read();
        var result = _mapper.MapToResult(spec, reader);

        Assert.Equal(5, result.EntityId);
        Assert.Equal("Project", result.EntityName);
    }

    public sealed class Projection
    {
        public int EntityId { get; set; }
        public string? EntityName { get; set; }
    }

    [Fact]
    public void MapToResult_Should_Throw_For_Null_Reader()
    {
        Assert.Throws<ArgumentNullException>(() => _mapper.MapToResult<MapEntity>(null!));
    }

    [Fact]
    public void MapToResult_Should_Throw_For_Null_Specification()
    {
        using var reader = CreateReader(new[] { "Id" }, new object[] { 1 });

        Assert.Throws<ArgumentNullException>(() => _mapper.MapToResult<MapEntity, MapEntity>(null!, reader));
    }

    private static DbDataReader CreateReader(string[] columnNames, object[] values)
    {
        var table = new System.Data.DataTable();
        foreach (string name in columnNames)
        {
            table.Columns.Add(name);
        }
        table.Rows.Add(values);
        return new DataTableReader(table);
    }
}

public sealed class MapEntity
{
    public int Id { get; set; }
    public string? Name { get; set; }
}

public sealed record MapRecord(int Id, string Name);

public sealed class ColumnAttributedEntity
{
    [Column("user_id")]
    public int UserId { get; set; }

    [Column("full_name")]
    public string? FullName { get; set; }
}
