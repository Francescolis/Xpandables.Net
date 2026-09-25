using System.Collections;
using System.Data.Common;
using System.Globalization;

namespace System.Data.Tests;

/// <summary>
/// The materialiser is resolved once per result set and reads a column with the reader's typed getter when its
/// type is the member's; client-side selectors are compiled once per structure.
/// </summary>
public sealed class DataMaterializerTests
{
	private readonly DataSqlMapper _mapper = new();

	[Fact]
	public void ValueColumnsOfTheMembersType_AreReadWithoutBoxing_AndReferencesOnce()
	{
		using CountingReader reader = Rows(("Id", typeof(int), [1, 2]), ("Name", typeof(string), ["a", "b"]));
		Func<DbDataReader, MaterializedEntity> materialize = _mapper.CreateMaterializer<MaterializedEntity>(reader);

		List<MaterializedEntity> read = [];
		while (reader.Read())
		{
			read.Add(materialize(reader));
		}

		Assert.Equal([1, 2], read.Select(e => e.Id));
		Assert.Equal(["a", "b"], read.Select(e => e.Name));
		// The ints through the typed getter; each string once, through GetValue, which does not box it.
		Assert.Equal(2, reader.TypedCalls["GetInt32"]);
		Assert.Equal(2, reader.GetValueCalls);
	}

	[Fact]
	public void AWidenedColumn_IsStillConverted()
	{
		// SQLite hands back an Int64 for an INTEGER column mapped to an int.
		using CountingReader reader = Rows(("Id", typeof(long), [7L]), ("Name", typeof(string), ["x"]));
		Func<DbDataReader, MaterializedEntity> materialize = _mapper.CreateMaterializer<MaterializedEntity>(reader);

		Assert.True(reader.Read());
		Assert.Equal(7, materialize(reader).Id);
	}

	[Fact]
	public void EnumsAndNullables_UseTheTypedGetterOfTheirStorage()
	{
		using CountingReader reader = Rows(("Status", typeof(int), [2, 1]), ("Score", typeof(decimal), [DBNull.Value, 1.5m]));
		Func<DbDataReader, StatusRow> materialize = _mapper.CreateMaterializer<StatusRow>(reader);

		Assert.True(reader.Read());
		StatusRow first = materialize(reader);
		Assert.True(reader.Read());
		StatusRow second = materialize(reader);

		Assert.Equal(RowStatus.Closed, first.Status);
		Assert.Null(first.Score);
		Assert.Equal(RowStatus.Open, second.Status);
		Assert.Equal(1.5m, second.Score);
		Assert.Equal(0, reader.GetValueCalls);
	}

	[Fact]
	public void AReaderOfBoxedValues_IsReadOnce_WithTheSameConversions()
	{
		var table = new DataTable { Locale = CultureInfo.InvariantCulture };
		table.Columns.Add("Status", typeof(int));
		table.Columns.Add("Score", typeof(long));
		table.Rows.Add(2, 7L);
		table.Rows.Add(DBNull.Value, DBNull.Value);
		using DataTableReader reader = table.CreateDataReader();
		Func<DbDataReader, WidenedRow> materialize = _mapper.CreateMaterializer<WidenedRow>(reader);

		Assert.True(reader.Read());
		WidenedRow first = materialize(reader);
		Assert.True(reader.Read());
		WidenedRow second = materialize(reader);

		Assert.Equal(RowStatus.Closed, first.Status);
		Assert.Equal(7, first.Score);
		Assert.Null(second.Status);
		Assert.Equal(-1, second.Score);
	}

	[Fact]
	public void ANullColumn_GivesAConstructorParameterItsDefault()
	{
		using CountingReader reader = Rows(("Id", typeof(int), [DBNull.Value]), ("Name", typeof(string), [DBNull.Value]));
		Func<DbDataReader, MaterializedRecord> materialize = _mapper.CreateMaterializer<MaterializedRecord>(reader);

		Assert.True(reader.Read());
		MaterializedRecord record = materialize(reader);

		Assert.Equal(0, record.Id);
		Assert.Null(record.Name);
	}

	[Fact]
	public void AQueryMaterializer_AppliesItsServerProjection()
	{
		using CountingReader reader = Rows(("Id", typeof(int), [3]), ("Name", typeof(string), ["n"]));
		DataQuery<MaterializedEntity, MaterializedRecord> query = DataQuery.For<MaterializedEntity>()
			.Select(e => new MaterializedRecord(e.Id, e.Name));

		Func<DbDataReader, MaterializedRecord> materialize = _mapper.CreateMaterializer(query, reader);

		Assert.True(reader.Read());
		Assert.Equal(new MaterializedRecord(3, "n"), materialize(reader));
	}

	[Fact]
	public void ClientSelectorsOfOneStructure_KeepTheirOwnCapturedValues()
	{
		string Map(int bonus)
		{
			DataQuery<MaterializedEntity, string> query = DataQuery.For<MaterializedEntity>()
				.Select(e => Suffix(e.Name, bonus));
			using CountingReader reader = Rows(("Id", typeof(int), [1]), ("Name", typeof(string), ["a"]));
			Func<DbDataReader, string> materialize = _mapper.CreateMaterializer(query, reader);
			Assert.True(reader.Read());
			return materialize(reader);
		}

		Assert.Equal("a-1", Map(1));
		Assert.Equal("a-2", Map(2));
		Assert.Equal("a-3", Map(3));
	}

	[Fact]
	public void ClientSelectorsCallingDifferentMethodsOfOneName_AreNotConfused()
	{
		DataQuery<MaterializedEntity, string> first = DataQuery.For<MaterializedEntity>().Select(e => FirstFormat.Format(e.Name));
		DataQuery<MaterializedEntity, string> second = DataQuery.For<MaterializedEntity>().Select(e => SecondFormat.Format(e.Name));

		Assert.Equal("first:a", MapOne(first));
		Assert.Equal("second:a", MapOne(second));
	}

	[Fact]
	public void AClientSelectorWithANestedLambda_IsCompiled()
	{
		int[] offsets = [1, 2, 3];
		DataQuery<MaterializedEntity, int> query = DataQuery.For<MaterializedEntity>()
			.Select(e => offsets.Select(o => o + e.Id).Sum() + Suffix(e.Name, 0).Length);

		using CountingReader reader = Rows(("Id", typeof(int), [10]), ("Name", typeof(string), ["ab"]));
		Func<DbDataReader, int> materialize = _mapper.CreateMaterializer(query, reader);

		Assert.True(reader.Read());
		Assert.Equal(36 + 2, materialize(reader));
	}

	[Fact]
	public void TheDefaultMaterializer_OfACustomMapper_MapsEachRow()
	{
		IDataSqlMapper custom = new RowByRowMapper();
		using CountingReader reader = Rows(("Id", typeof(int), [5]));

		Func<DbDataReader, int> materialize = custom.CreateMaterializer<int>(reader);

		Assert.True(reader.Read());
		Assert.Equal(5, materialize(reader));
	}

	private string MapOne(DataQuery<MaterializedEntity, string> query)
	{
		using CountingReader reader = Rows(("Id", typeof(int), [1]), ("Name", typeof(string), ["a"]));
		Func<DbDataReader, string> materialize = _mapper.CreateMaterializer(query, reader);
		Assert.True(reader.Read());
		return materialize(reader);
	}

	private static string Suffix(string? name, int bonus) => bonus == 0 ? name ?? string.Empty : $"{name}-{bonus}";

	private static CountingReader Rows(params (string Name, Type Type, object[] Values)[] columns)
	{
		var table = new DataTable { Locale = CultureInfo.InvariantCulture };
		foreach ((string name, Type type, _) in columns)
		{
			table.Columns.Add(name, type);
		}

		for (int row = 0; row < columns[0].Values.Length; row++)
		{
			table.Rows.Add([.. columns.Select(c => c.Values[row])]);
		}

		return new CountingReader(table.CreateDataReader());
	}

	public sealed class MaterializedEntity
	{
		public int Id { get; set; }

		public string? Name { get; set; }
	}

	public sealed record MaterializedRecord(int Id, string? Name);

	public enum RowStatus
	{
		Open = 1,
		Closed = 2,
	}

	public sealed class WidenedRow
	{
		public RowStatus? Status { get; set; }

		// A long column into an int property: widened by the provider, converted by the mapper.
		public int Score { get; set; } = -1;
	}

	public sealed class StatusRow
	{
		public RowStatus? Status { get; set; }

		public decimal? Score { get; set; }
	}

	private static class FirstFormat
	{
		public static string Format(string? value) => $"first:{value}";
	}

	private static class SecondFormat
	{
		public static string Format(string? value) => $"second:{value}";
	}

	private sealed class RowByRowMapper : IDataSqlMapper
	{
		public TResult MapToResult<TResult>(DbDataReader reader) => (TResult)reader.GetValue(0);

		public TResult MapToScalar<TResult>(DbDataReader reader) => (TResult)reader.GetValue(0);

		public TResult MapToResult<TData, TResult>(IDataQuery<TData, TResult> query, DbDataReader reader)
			where TData : class => (TResult)reader.GetValue(0);
	}

	/// <summary>Counts the boxed and the typed reads made through it.</summary>
	private sealed class CountingReader(DbDataReader inner) : DbDataReader
	{
		public int GetValueCalls { get; private set; }

		public Dictionary<string, int> TypedCalls { get; } = [];

		private T Typed<T>(string name, T value)
		{
			TypedCalls[name] = TypedCalls.GetValueOrDefault(name) + 1;
			return value;
		}

		public override object GetValue(int ordinal)
		{
			GetValueCalls++;
			return inner.GetValue(ordinal);
		}

		public override bool GetBoolean(int ordinal) => Typed(nameof(GetBoolean), inner.GetBoolean(ordinal));
		public override byte GetByte(int ordinal) => Typed(nameof(GetByte), inner.GetByte(ordinal));
		public override char GetChar(int ordinal) => Typed(nameof(GetChar), inner.GetChar(ordinal));
		public override DateTime GetDateTime(int ordinal) => Typed(nameof(GetDateTime), inner.GetDateTime(ordinal));
		public override decimal GetDecimal(int ordinal) => Typed(nameof(GetDecimal), inner.GetDecimal(ordinal));
		public override double GetDouble(int ordinal) => Typed(nameof(GetDouble), inner.GetDouble(ordinal));
		public override float GetFloat(int ordinal) => Typed(nameof(GetFloat), inner.GetFloat(ordinal));
		public override Guid GetGuid(int ordinal) => Typed(nameof(GetGuid), inner.GetGuid(ordinal));
		public override short GetInt16(int ordinal) => Typed(nameof(GetInt16), inner.GetInt16(ordinal));
		public override int GetInt32(int ordinal) => Typed(nameof(GetInt32), inner.GetInt32(ordinal));
		public override long GetInt64(int ordinal) => Typed(nameof(GetInt64), inner.GetInt64(ordinal));
		public override string GetString(int ordinal) => Typed(nameof(GetString), inner.GetString(ordinal));

		public override int FieldCount => inner.FieldCount;
		public override bool HasRows => inner.HasRows;
		public override bool IsClosed => inner.IsClosed;
		public override int RecordsAffected => inner.RecordsAffected;
		public override int Depth => inner.Depth;
		public override object this[int ordinal] => GetValue(ordinal);
		public override object this[string name] => GetValue(GetOrdinal(name));
		public override bool Read() => inner.Read();
		public override bool NextResult() => inner.NextResult();
		public override string GetName(int ordinal) => inner.GetName(ordinal);
		public override int GetOrdinal(string name) => inner.GetOrdinal(name);
		public override Type GetFieldType(int ordinal) => inner.GetFieldType(ordinal);
		public override string GetDataTypeName(int ordinal) => inner.GetDataTypeName(ordinal);
		public override bool IsDBNull(int ordinal) => inner.IsDBNull(ordinal);
		public override int GetValues(object[] values) => inner.GetValues(values);
		public override IEnumerator GetEnumerator() => inner.GetEnumerator();
		public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => inner.GetBytes(ordinal, dataOffset, buffer, bufferOffset, length);
		public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => inner.GetChars(ordinal, dataOffset, buffer, bufferOffset, length);

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				inner.Dispose();
			}

			base.Dispose(disposing);
		}
	}
}
