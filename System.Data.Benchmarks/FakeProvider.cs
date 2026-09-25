using System.Collections;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace System.Data.Benchmarks;

/// <summary>
/// An ADO.NET provider without a database: commands return <see cref="Product"/> rows from memory. Its reader
/// behaves as real providers do — typed getters return the stored value, <see cref="DbDataReader.GetValue"/> boxes
/// it on every call — so that the benchmarks measure the boxing a mapper pays, which a <c>DataTableReader</c>
/// (whose values are already boxed) hides.
/// </summary>
public sealed class FakeDataSource(int rowCount) : DbDataSource
{
	private readonly ProductRows _rows = new(rowCount);

	public override string ConnectionString => "fake";

	protected override DbConnection CreateDbConnection() => new FakeConnection(_rows);

	private sealed class FakeConnection(ProductRows rows) : DbConnection
	{
		private ConnectionState _state = ConnectionState.Closed;

		[AllowNull]
		public override string ConnectionString { get; set; } = "fake";
		public override string Database => "fake";
		public override string DataSource => "fake";
		public override string ServerVersion => "1";
		public override ConnectionState State => _state;

		public override void ChangeDatabase(string databaseName) { }
		public override void Close() => _state = ConnectionState.Closed;
		public override void Open() => _state = ConnectionState.Open;
		public override Task OpenAsync(CancellationToken cancellationToken)
		{
			Open();
			return Task.CompletedTask;
		}

		protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();
		protected override DbCommand CreateDbCommand() => new FakeCommand(this, rows);
	}

	private sealed class FakeCommand(DbConnection connection, ProductRows rows) : DbCommand
	{
		private readonly FakeParameters _parameters = [];

		[AllowNull]
		public override string CommandText { get; set; } = string.Empty;
		public override int CommandTimeout { get; set; }
		public override CommandType CommandType { get; set; }
		public override bool DesignTimeVisible { get; set; }
		public override UpdateRowSource UpdatedRowSource { get; set; }
		protected override DbConnection? DbConnection { get; set; } = connection;
		protected override DbParameterCollection DbParameterCollection => _parameters;
		protected override DbTransaction? DbTransaction { get; set; }

		public override void Cancel() { }
		public override int ExecuteNonQuery() => 1;
		public override object? ExecuteScalar() => (long)rows.Count;
		public override void Prepare() { }
		protected override DbParameter CreateDbParameter() => new FakeParameter();
		protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) =>
			new ProductReader(rows, (behavior & CommandBehavior.SingleRow) != 0);
	}

	private sealed class FakeParameter : DbParameter
	{
		public override DbType DbType { get; set; }
		public override ParameterDirection Direction { get; set; } = ParameterDirection.Input;
		public override bool IsNullable { get; set; }
		[AllowNull]
		public override string ParameterName { get; set; } = string.Empty;
		public override int Size { get; set; }
		[AllowNull]
		public override string SourceColumn { get; set; } = string.Empty;
		public override bool SourceColumnNullMapping { get; set; }
		public override object? Value { get; set; }
		public override void ResetDbType() { }
	}

	private sealed class FakeParameters : DbParameterCollection, IEnumerable<DbParameter>
	{
		private readonly List<DbParameter> _items = [];

		public override int Count => _items.Count;
		public override object SyncRoot => _items;

		public override int Add(object value)
		{
			_items.Add((DbParameter)value);
			return _items.Count - 1;
		}

		public override void AddRange(Array values)
		{
			foreach (object value in values)
			{
				_ = Add(value);
			}
		}

		public override void Clear() => _items.Clear();
		public override bool Contains(object value) => _items.Contains((DbParameter)value);
		public override bool Contains(string value) => IndexOf(value) >= 0;
		public override void CopyTo(Array array, int index) => ((ICollection)_items).CopyTo(array, index);
		public override IEnumerator GetEnumerator() => _items.GetEnumerator();
		IEnumerator<DbParameter> IEnumerable<DbParameter>.GetEnumerator() => _items.GetEnumerator();
		public override int IndexOf(object value) => _items.IndexOf((DbParameter)value);
		public override int IndexOf(string parameterName) => _items.FindIndex(p => p.ParameterName == parameterName);
		public override void Insert(int index, object value) => _items.Insert(index, (DbParameter)value);
		public override void Remove(object value) => _items.Remove((DbParameter)value);
		public override void RemoveAt(int index) => _items.RemoveAt(index);
		public override void RemoveAt(string parameterName) => _items.RemoveAt(IndexOf(parameterName));
		protected override DbParameter GetParameter(int index) => _items[index];
		protected override DbParameter GetParameter(string parameterName) => _items[IndexOf(parameterName)];
		protected override void SetParameter(int index, DbParameter value) => _items[index] = value;
		protected override void SetParameter(string parameterName, DbParameter value) => _items[IndexOf(parameterName)] = value;
	}

	/// <summary>The rows, stored by column with their own types.</summary>
	private sealed class ProductRows
	{
		public ProductRows(int count)
		{
			Count = count;
			Ids = new int[count];
			Names = new string[count];
			Prices = new decimal[count];
			Actives = new bool[count];
			Categories = new int[count];
			Created = new DateTime[count];
			var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
			for (int i = 0; i < count; i++)
			{
				Ids[i] = i;
				Names[i] = $"Product {i}";
				Prices[i] = 10m + i;
				Actives[i] = true;
				Categories[i] = 3;
				Created[i] = start.AddMinutes(i);
			}
		}

		public int Count { get; }
		public int[] Ids { get; }
		public string[] Names { get; }
		public decimal[] Prices { get; }
		public bool[] Actives { get; }
		public int[] Categories { get; }
		public DateTime[] Created { get; }
	}

	private sealed class ProductReader(ProductRows rows, bool singleRow) : DbDataReader
	{
		private static readonly string[] Names = ["Id", "Name", "Price", "IsActive", "CategoryId", "CreatedAt"];
		private static readonly Type[] Types = [typeof(int), typeof(string), typeof(decimal), typeof(bool), typeof(int), typeof(DateTime)];

		private int _row = -1;
		private bool _closed;

		public override int FieldCount => Names.Length;
		public override bool HasRows => rows.Count > 0;
		public override bool IsClosed => _closed;
		public override int RecordsAffected => -1;
		public override int Depth => 0;
		public override object this[int ordinal] => GetValue(ordinal);
		public override object this[string name] => GetValue(GetOrdinal(name));

		public override bool Read() => ++_row < (singleRow ? Math.Min(1, rows.Count) : rows.Count);
		public override bool NextResult() => false;
		public override void Close() => _closed = true;

		public override string GetName(int ordinal) => Names[ordinal];
		public override int GetOrdinal(string name) => Array.FindIndex(Names, n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
		public override Type GetFieldType(int ordinal) => Types[ordinal];
		public override string GetDataTypeName(int ordinal) => Types[ordinal].Name;
		public override bool IsDBNull(int ordinal) => false;

		public override int GetInt32(int ordinal) => ordinal switch
		{
			0 => rows.Ids[_row],
			4 => rows.Categories[_row],
			_ => throw new InvalidCastException(),
		};

		public override string GetString(int ordinal) => ordinal == 1 ? rows.Names[_row] : throw new InvalidCastException();
		public override decimal GetDecimal(int ordinal) => ordinal == 2 ? rows.Prices[_row] : throw new InvalidCastException();
		public override bool GetBoolean(int ordinal) => ordinal == 3 ? rows.Actives[_row] : throw new InvalidCastException();
		public override DateTime GetDateTime(int ordinal) => ordinal == 5 ? rows.Created[_row] : throw new InvalidCastException();
		public override long GetInt64(int ordinal) => GetInt32(ordinal);

		// Boxes on every call, as providers do.
		public override object GetValue(int ordinal) => ordinal switch
		{
			0 or 4 => GetInt32(ordinal),
			1 => GetString(ordinal),
			2 => GetDecimal(ordinal),
			3 => GetBoolean(ordinal),
			5 => GetDateTime(ordinal),
			_ => throw new IndexOutOfRangeException(),
		};

		public override T GetFieldValue<T>(int ordinal)
		{
			if (typeof(T) == typeof(int)) { int value = GetInt32(ordinal); return Unsafe.As<int, T>(ref value); }
			if (typeof(T) == typeof(decimal)) { decimal value = GetDecimal(ordinal); return Unsafe.As<decimal, T>(ref value); }
			if (typeof(T) == typeof(bool)) { bool value = GetBoolean(ordinal); return Unsafe.As<bool, T>(ref value); }
			if (typeof(T) == typeof(DateTime)) { DateTime value = GetDateTime(ordinal); return Unsafe.As<DateTime, T>(ref value); }
			if (typeof(T) == typeof(long)) { long value = GetInt64(ordinal); return Unsafe.As<long, T>(ref value); }
			return (T)GetValue(ordinal);
		}

		public override int GetValues(object[] values)
		{
			int count = Math.Min(values.Length, FieldCount);
			for (int i = 0; i < count; i++)
			{
				values[i] = GetValue(i);
			}

			return count;
		}

		public override IEnumerator GetEnumerator() => new DbEnumerator(this);

		public override byte GetByte(int ordinal) => throw new NotSupportedException();
		public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();
		public override char GetChar(int ordinal) => throw new NotSupportedException();
		public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();
		public override double GetDouble(int ordinal) => throw new NotSupportedException();
		public override float GetFloat(int ordinal) => throw new NotSupportedException();
		public override Guid GetGuid(int ordinal) => throw new NotSupportedException();
		public override short GetInt16(int ordinal) => throw new NotSupportedException();
	}
}
