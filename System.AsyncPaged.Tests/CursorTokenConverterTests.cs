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
using System.Globalization;
using System.Linq.Expressions;

namespace System.AsyncPaged.Tests;

/// <summary>
/// The key of a cursor token is formatted invariantly and without reflection (a direct call chosen once per key type),
/// so a token issued by one server reads on any other; the parse of a token's key is checked when the token is read.
/// </summary>
public sealed class CursorTokenConverterTests
{
	private enum Rank
	{
		Bronze = 0,
		Gold = 1
	}

	private sealed record Item(int Id, string Name, Guid Uid, Rank Rank, decimal Amount, DateTimeOffset At);

	private static readonly Item s_item = new(
		42, "a b/c", Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"), Rank.Gold, 1.5m, new DateTimeOffset(2026, 8, 9, 13, 45, 30, TimeSpan.Zero));

	private static string KeyOf<TKey>(Expression<Func<Item, TKey>> selector, Func<Item, TKey> keyOf)
	{
		CursorOptions<Item> options = CursorOptions.Create(selector, keyOf);
		return options.ParseToken(options.FormatToken(s_item))!.Value.Key!;
	}

	[Fact]
	public void Int32_IsInvariant() => Assert.Equal("42", KeyOf(i => i.Id, i => i.Id));

	[Fact]
	public void String_IsUnaltered() => Assert.Equal("a b/c", KeyOf(i => i.Name, i => i.Name));

	[Fact]
	public void Guid_IsTheDFormat() => Assert.Equal("0f8fad5b-d9cb-469f-a165-70867728950e", KeyOf(i => i.Uid, i => i.Uid));

	[Fact]
	public void Enum_IsItsName() => Assert.Equal("Gold", KeyOf(i => i.Rank, i => i.Rank));

	[Fact]
	public void DateTimeOffset_IsTheRoundTripFormat() => Assert.Equal("2026-08-09T13:45:30.0000000+00:00", KeyOf(i => i.At, i => i.At));

	[Fact]
	public void Decimal_IsInvariantWhateverTheCulture()
	{
		CultureInfo original = CultureInfo.CurrentCulture;
		try
		{
			// A token is issued by one machine and read by another: under a culture whose decimal separator is ',' a
			// culture-sensitive format would write a key an invariant machine misreads.
			CultureInfo.CurrentCulture = new CultureInfo("de-DE");

			Assert.Equal("1.5", KeyOf(i => i.Amount, i => i.Amount));
		}
		finally
		{
			CultureInfo.CurrentCulture = original;
		}
	}

#pragma warning disable CA1069, CA1712, IDE1006 // members differing only by case are the point of the test
	internal enum Cased
	{
		Alpha = 1,
		alpha = 2,
		ALPHA = 3
	}
#pragma warning restore CA1069, CA1712, IDE1006

	internal sealed record CasedRow(Cased Key, int Id);

	[Fact] // a token's enum key is parsed case-sensitively: after `alpha` comes `ALPHA`, not `alpha` again
	public async Task Enum_MembersDifferingOnlyByCase_AreDistinctPositions()
	{
		CursorOptions<CasedRow> cursor = CursorOptions.Create<CasedRow, Cased>(r => r.Key, r => r.Key);
		CasedRow[] rows = [new(Cased.Alpha, 1), new(Cased.alpha, 2), new(Cased.ALPHA, 3)];
		List<int> read = [];
		ContinuationToken? applied = null;
		do
		{
			await using IAsyncPagedEnumerable<CasedRow> page = rows.AsQueryable().Take(1)
				.ToAsyncPagedEnumerable(cursor.WithAppliedToken(applied), new PaginationOptions());
			read.AddRange((await page.ToListAsync()).Select(r => r.Id));
			applied = cursor.ParseToken((await page.GetPaginationAsync()).ContinuationToken);
		}
		while (applied is not null && read.Count <= rows.Length);

		Assert.Equal([1, 2, 3], read);
	}

	[Fact]
	public void UnsupportedKey_IsRefused()
	{
		NotSupportedException exception = Assert.Throws<NotSupportedException>(
			() => CursorOptions.Create<Item, Uri>(i => new Uri("https://example.test"), i => new Uri("https://example.test")));

		Assert.Contains("is not a supported cursor key type", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void CustomFormatterAndParser_ReplaceTheBuiltInConversion()
	{
		CursorOptions<Item> options = CursorOptions.For<Item>()
			.WithKey(i => i.Id, i => i.Id)
			.WithFormatter(id => string.Create(CultureInfo.InvariantCulture, $"id{id}"))
			.WithParser(text => int.Parse(text.AsSpan(2), CultureInfo.InvariantCulture))
			.Unique()
			.Build();

		Assert.Equal("id42", options.ParseToken(options.FormatToken(s_item))!.Value.Key);
		Assert.Throws<CursorTokenException>(() => options.ParseToken(ContinuationToken.ForCursor("42").Format())); // the parser refuses it
	}
}
