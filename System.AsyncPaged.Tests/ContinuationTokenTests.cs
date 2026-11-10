using System.Buffers.Text;

namespace System.AsyncPaged.Tests;

/// <summary>The continuation token (spec D2): one opaque format for offsets and cursors, read back by the library that
/// wrote it, optionally signed.</summary>
public sealed class ContinuationTokenTests
{
	private static readonly byte[] s_key = [.. Enumerable.Range(1, 32).Select(i => (byte)i)];
	private static readonly byte[] s_otherKey = [.. Enumerable.Range(100, 32).Select(i => (byte)i)];

	[Fact]
	public void Offset_RoundTrips()
	{
		ContinuationToken token = ContinuationToken.Parse(ContinuationToken.ForOffset(40).Format());

		Assert.Equal((ContinuationTokenKind.Offset, 40L, (string?)null, (string?)null), (token.Kind, token.Offset, token.Key, token.TieBreaker));
	}

	[Theory]
	[InlineData("42", null)]
	[InlineData("2026-11-10T12:00:00.0000000+00:00", "0f8fad5b-d9cb-469f-a165-70867728950e")]
	[InlineData("", "")]
	[InlineData("é/ü?&=", "a b")]
	public void Cursor_RoundTrips(string key, string? tieBreaker)
	{
		ContinuationToken token = ContinuationToken.Parse(ContinuationToken.ForCursor(key, tieBreaker).Format());

		Assert.Equal((ContinuationTokenKind.Cursor, key, tieBreaker), (token.Kind, token.Key, token.TieBreaker));
	}

	[Fact] // the defect: the library wrote "cursor:…" and "offset:…", and its own parser refused the first
	public void Parse_ReadsWhatFormatWrites_ForBothKinds()
	{
		Assert.Equal(ContinuationToken.ForOffset(7), ContinuationToken.Parse(ContinuationToken.ForOffset(7).Format()));
		Assert.Equal(ContinuationToken.ForCursor("k", "t"), ContinuationToken.Parse(ContinuationToken.ForCursor("k", "t").Format()));
	}

	[Fact]
	public void Format_IsUrlSafe()
	{
		string text = ContinuationToken.ForCursor(new string('?', 200), "~~~").Format();

		Assert.DoesNotContain('+', text);
		Assert.DoesNotContain('/', text);
		Assert.DoesNotContain('=', text);
	}

	[Theory]
	[InlineData("offset:5")]  // not base64url
	[InlineData("cursor:42")] // not base64url
	[InlineData("!!!")]
	[InlineData("AQ")]        // 01: no kind
	[InlineData("AgEF")]      // 02 01 05: version 2
	[InlineData("AQkF")]      // 01 09 05: kind 9
	[InlineData("AQEFAA")]    // 01 01 05 00: a byte after the offset
	[InlineData("AQGA")]      // 01 01 80: a truncated varint
	[InlineData("AQIDAWE")]   // 01 02 03 01 61: three strings in a cursor
	[InlineData("AQAF")]      // 01 00 05: kind None
	[InlineData("AQGFAA")]    // 01 01 85 00: an overlong varint
	[InlineData("AQH___________8B")] // 01 01, nine FF, 01: an offset above long.MaxValue
	[InlineData("AQIBBWE")]   // 01 02 01 05 61: a string longer than the bytes left
	[InlineData("AQIBAf8")]   // 01 02 01 01 FF: a string that is not UTF-8
	public void Malformed_IsACursorTokenException(string text) =>
		Assert.Throws<CursorTokenException>(() => ContinuationToken.Parse(text));

	[Fact]
	public void EmptyOrTooLong_IsACursorTokenException()
	{
		Assert.Throws<CursorTokenException>(() => ContinuationToken.Parse(string.Empty));
		Assert.Throws<CursorTokenException>(() => ContinuationToken.Parse(new string('A', ContinuationToken.MaxLength + 1)));
	}

	[Fact]
	public void Signed_RoundTrips_AndAppendsA32ByteHmac()
	{
		var protector = new HmacCursorTokenProtector(s_key);

		string signed = ContinuationToken.ForOffset(40).Format(protector);

		Assert.Equal(
			Base64Url.DecodeFromChars(ContinuationToken.ForOffset(40).Format()).Length + HmacCursorTokenProtector.SignatureLength,
			Base64Url.DecodeFromChars(signed).Length);
		Assert.Equal(ContinuationToken.ForOffset(40), ContinuationToken.Parse(signed, protector));
	}

	[Fact]
	public void Signed_AlteredOrOtherKey_IsACursorTokenException()
	{
		var protector = new HmacCursorTokenProtector(s_key);
		string signed = ContinuationToken.ForOffset(40).Format(protector);
		byte[] altered = Base64Url.DecodeFromChars(signed);
		altered[2] ^= 0x01;

		Assert.Throws<CursorTokenException>(() => ContinuationToken.Parse(Base64Url.EncodeToString(altered), protector));
		Assert.Throws<CursorTokenException>(() => ContinuationToken.Parse(signed, new HmacCursorTokenProtector(s_otherKey)));
		Assert.Throws<CursorTokenException>(() => ContinuationToken.Parse(ContinuationToken.ForOffset(40).Format(), protector));
		Assert.Throws<CursorTokenException>(() => ContinuationToken.Parse(signed)); // the signature is not part of the payload
	}

	[Fact]
	public void HmacKey_ShorterThan32Bytes_Throws() =>
		Assert.Throws<ArgumentException>(() => new HmacCursorTokenProtector(new byte[31]));

	[Fact]
	public void InvalidArguments_Throw()
	{
		Assert.Throws<ArgumentOutOfRangeException>(() => ContinuationToken.ForOffset(-1));
		Assert.Throws<ArgumentNullException>(() => ContinuationToken.ForCursor(null!));
		Assert.Throws<ArgumentNullException>(() => ContinuationToken.Parse(null!));
		Assert.Throws<InvalidOperationException>(() => default(ContinuationToken).Format());
	}

	[Fact]
	public void LoneSurrogate_IsRejected()
	{
		Assert.Throws<ArgumentException>(() => ContinuationToken.ForCursor("\uD800"));
		Assert.Throws<ArgumentException>(() => ContinuationToken.ForCursor("a", "\uDC00x"));
		Assert.Equal("😀", ContinuationToken.Parse(ContinuationToken.ForCursor("😀").Format()).Key);
	}

	[Fact] // Format never writes a token that Parse refuses
	public void TooLongForAToken_FormatThrows_AtTheBoundary()
	{
		var protector = new HmacCursorTokenProtector(s_key);

		Assert.Equal(3067, ContinuationToken.Parse(ContinuationToken.ForCursor(new string('a', 3067)).Format()).Key!.Length);
		Assert.Throws<InvalidOperationException>(() => ContinuationToken.ForCursor(new string('a', 3068)).Format());
		Assert.Throws<InvalidOperationException>(() => ContinuationToken.ForCursor(new string('a', 3100)).Format());
		Assert.Equal(3035, ContinuationToken.Parse(ContinuationToken.ForCursor(new string('a', 3035)).Format(protector), protector).Key!.Length);
		Assert.Throws<InvalidOperationException>(() => ContinuationToken.ForCursor(new string('a', 3036)).Format(protector));
	}

	[Fact] // the offset token of a query is read back
	public async Task TheOffsetTokenOfAQuery_IsReadBack()
	{
		Pagination pagination = await Enumerable.Range(1, 50).AsQueryable().Skip(20).Take(10).ToAsyncPagedEnumerable().GetPaginationAsync();

		Assert.Equal(30, ContinuationToken.Parse(pagination.ContinuationToken!).Offset);
	}
}
