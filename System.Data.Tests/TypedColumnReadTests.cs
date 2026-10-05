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
namespace System.Data.Tests;

/// <summary>
/// A column whose field type is the value's type is read with the provider's typed getter (no box); any other column is
/// read as an object and converted.
/// </summary>
public sealed class TypedColumnReadTests
{
	private static readonly Guid Key = Guid.CreateVersion7();
	private static readonly DateTime When = new(2026, 10, 5, 12, 0, 0, DateTimeKind.Utc);

	private static FakeRowReader Reader(Type type, object value)
	{
		var reader = new FakeRowReader(["Value"], [type], [[value]]);
		Assert.True(reader.Read());
		return reader;
	}

	[Fact]
	public void A_value_of_the_field_type_is_read_with_the_typed_getter()
	{
		Assert.True(Read<bool>(typeof(bool), true));
		Assert.Equal((byte)7, Read<byte>(typeof(byte), (byte)7));
		Assert.Equal((short)7, Read<short>(typeof(short), (short)7));
		Assert.Equal(7, Read<int>(typeof(int), 7));
		Assert.Equal(7L, Read<long>(typeof(long), 7L));
		Assert.Equal(7.5f, Read<float>(typeof(float), 7.5f));
		Assert.Equal(7.5, Read<double>(typeof(double), 7.5));
		Assert.Equal(7.5m, Read<decimal>(typeof(decimal), 7.5m));
		Assert.Equal(When, Read<DateTime>(typeof(DateTime), When));
		Assert.Equal(Key, Read<Guid>(typeof(Guid), Key));
		Assert.Equal("text", Read<string>(typeof(string), "text"));

		static T Read<T>(Type type, object value)
		{
			FakeRowReader reader = Reader(type, value);
			T result = DataRecordValue.Read<T>(reader, 0);
			Assert.Equal(0, reader.UntypedReads);
			return result;
		}
	}

	[Fact]
	public void A_nullable_value_of_the_field_type_is_read_with_the_typed_getter()
	{
		FakeRowReader reader = Reader(typeof(decimal), 7.5m);

		Assert.Equal(7.5m, DataRecordValue.Read<decimal?>(reader, 0));
		Assert.Equal(0, reader.UntypedReads);
	}

	[Fact]
	public void A_value_of_another_field_type_is_converted()
	{
		FakeRowReader widened = Reader(typeof(long), 7L);
		Assert.Equal(7, DataRecordValue.Read<int>(widened, 0));
		Assert.Equal(1, widened.UntypedReads);

		Assert.Equal(DayOfWeek.Friday, DataRecordValue.Read<DayOfWeek>(Reader(typeof(int), 5), 0));
		Assert.Equal(Key, DataRecordValue.Read<Guid>(Reader(typeof(string), Key.ToString()), 0));
		Assert.Equal(7.5, DataRecordValue.Read<double>(Reader(typeof(decimal), 7.5m), 0));
	}

	[Fact]
	public void A_null_of_the_field_type_is_the_default_or_refused_for_a_constructor_argument()
	{
		var reader = new FakeRowReader(["Value"], [typeof(int)], [[null]]);
		Assert.True(reader.Read());

		Assert.Equal(0, DataRecordValue.Read<int>(reader, 0));
		Assert.Null(DataRecordValue.Read<int?>(reader, 0));
		Assert.Null(DataRecordValue.ReadArgument<int?>(reader, 0, "value"));
		InvalidCastException refused = Assert.Throws<InvalidCastException>(() => DataRecordValue.ReadArgument<int>(reader, 0, "value"));
		Assert.Contains("'value'", refused.Message, StringComparison.Ordinal);
		Assert.Equal(0, reader.UntypedReads);
	}

	[Fact]
	public void A_char_is_converted_since_providers_do_not_all_read_it_typed()
	{
		FakeRowReader reader = Reader(typeof(char), 'x');

		Assert.Equal('x', DataRecordValue.Read<char>(reader, 0));
		Assert.Equal(1, reader.UntypedReads);
	}

	[Fact]
	public void Reading_value_types_of_the_field_type_allocates_nothing()
	{
		var reader = new FakeRowReader(
			["Id", "Count", "Amount", "When"],
			[typeof(Guid), typeof(int), typeof(decimal), typeof(DateTime)],
			[[Key, 7, 7.5m, When]]);
		Assert.True(reader.Read());
		Consume(reader);

		long before = GC.GetAllocatedBytesForCurrentThread();
		for (int i = 0; i < 1000; i++)
		{
			Consume(reader);
		}

		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

		static void Consume(FakeRowReader reader)
		{
			_ = DataRecordValue.Read<Guid>(reader, 0);
			_ = DataRecordValue.Read<int>(reader, 1);
			_ = DataRecordValue.Read<decimal?>(reader, 2);
			_ = DataRecordValue.Read<DateTime>(reader, 3);
		}
	}
}
