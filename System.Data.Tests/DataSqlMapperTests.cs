using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;

namespace System.Data.Tests;

public sealed class DataSqlMapperTests
{
    private readonly DataSqlMapper _mapper = new();

    [Fact]
    public void MapToResult_Should_Map_Scalar_Type()
    {
        using DbDataReader reader = CreateReader(new[] { "Value" }, new object[] { 42 });

        reader.Read();
        int result = _mapper.MapToResult<int>(reader);

        Assert.Equal(42, result);
    }

    [Fact]
    public void MapToResult_Should_Map_String()
    {
        using DbDataReader reader = CreateReader(new[] { "Name" }, new object[] { "Hello" });

        reader.Read();
        string? result = _mapper.MapToResult<string>(reader);

        Assert.Equal("Hello", result);
    }

    [Fact]
    public void MapToResult_Should_Map_To_Class_By_Property()
    {
        using DbDataReader reader = CreateReader(new[] { "Id", "Name" }, new object[] { 1, "Test" });

        reader.Read();
		MapEntity result = _mapper.MapToResult<MapEntity>(reader);

        Assert.NotNull(result);
        Assert.Equal(1, result.Id);
        Assert.Equal("Test", result.Name);
    }

    [Fact]
    public void MapToResult_Should_Map_To_Record()
    {
        using DbDataReader reader = CreateReader(new[] { "Id", "Name" }, new object[] { 100, "Record" });

        reader.Read();
		MapRecord result = _mapper.MapToResult<MapRecord>(reader);

        Assert.Equal(100, result.Id);
        Assert.Equal("Record", result.Name);
    }

    [Fact]
    public void MapToResult_Should_Map_To_Record_With_ColumnAttribute()
    {
        using DbDataReader reader = CreateReader(new[] { "user_id", "full_name" }, new object[] { 42, "John" });

        reader.Read();
		ColumnAttributedEntity result = _mapper.MapToResult<ColumnAttributedEntity>(reader);

        Assert.Equal(42, result.UserId);
        Assert.Equal("John", result.FullName);
    }

    [Fact]
    public void MapToResult_Should_Handle_Null_Values()
    {
        using DbDataReader reader = CreateReader(new[] { "Id", "Name" }, new object[] { DBNull.Value, DBNull.Value });

        reader.Read();
		MapEntity result = _mapper.MapToResult<MapEntity>(reader);

        Assert.NotNull(result);
        Assert.Equal(0, result.Id);
        Assert.Null(result.Name);
    }

    [Fact]
    public void MapToResult_With_Specification_Identity_Should_Map_Entity()
    {
        using DbDataReader reader = CreateReader(new[] { "Id", "Name" }, new object[] { 10, "Spec" });
		DataSpecification<MapEntity, MapEntity> spec = DataSpecification.For<MapEntity>().Build();

        reader.Read();
		MapEntity result = _mapper.MapToResult(spec, reader);

        Assert.NotNull(result);
        Assert.Equal(10, result.Id);
        Assert.Equal("Spec", result.Name);
    }

    [Fact]
    public void MapToResult_With_Projection_Should_Apply_Client_Selector()
    {
        using DbDataReader reader = CreateReader(new[] { "EntityId", "EntityName" }, new object[] { 5, "Project" });
		DataSpecification<MapEntity, Projection> spec = DataSpecification.For<MapEntity>()
            .Select(e => new Projection { EntityId = e.Id, EntityName = e.Name });

        reader.Read();
		Projection result = _mapper.MapToResult(spec, reader);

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
        using DbDataReader reader = CreateReader(new[] { "Id" }, new object[] { 1 });

        Assert.Throws<ArgumentNullException>(() => _mapper.MapToResult<MapEntity, MapEntity>(null!, reader));
    }

    [Fact]
    public void MapToResult_Should_Map_Every_Row_Of_A_Reader()
    {
        // The plan built for the first row is reused for the rest; each row must still
        // read its own values.
        using DbDataReader reader = CreateReader(
            CreateTable(["Id", "Name"], [1, "One"], [2, "Two"], [3, "Three"]));

        var mapped = new List<MapEntity>();
        while (reader.Read())
        {
            mapped.Add(_mapper.MapToResult<MapEntity>(reader));
        }

        Assert.Equal([1, 2, 3], mapped.Select(e => e.Id));
        Assert.Equal(["One", "Two", "Three"], mapped.Select(e => e.Name));
    }

    [Fact]
    public void MapToResult_Should_Rebuild_Plan_When_The_Reader_Moves_To_A_Different_Shape()
    {
        // One reader instance, two result sets whose columns are the same names at swapped
        // ordinals. A plan cached against the first shape would read Id out of the Name column.
        using DbDataReader reader = CreateReader(
            CreateTable(["Id", "Name"], [1, "Alpha"]),
            CreateTable(["Name", "Id"], ["Bravo", 2]));

        Assert.True(reader.Read());
        MapEntity first = _mapper.MapToResult<MapEntity>(reader);

        Assert.True(reader.NextResult());
        Assert.True(reader.Read());
        MapEntity second = _mapper.MapToResult<MapEntity>(reader);

        Assert.Equal(1, first.Id);
        Assert.Equal("Alpha", first.Name);
        Assert.Equal(2, second.Id);
        Assert.Equal("Bravo", second.Name);
    }

    private static DataTable CreateTable(string[] columnNames, params object[][] rows)
    {
        var table = new DataTable { Locale = Globalization.CultureInfo.InvariantCulture };
        foreach (string name in columnNames)
        {
            table.Columns.Add(name);
        }

        foreach (object[] row in rows)
        {
            table.Rows.Add(row);
        }

        return table;
    }

    private static DbDataReader CreateReader(params DataTable[] tables) => new DataTableReader(tables);

    private static DbDataReader CreateReader(string[] columnNames, object[] values) =>
        new DataTableReader(CreateTable(columnNames, values));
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
