namespace System.Tests;

// Characterization of MimeTypes as shipped in 10.0.x (commit a7029876), except for case: 10.0.x matched
// case-sensitively because ToFrozenDictionary() dropped the table's OrdinalIgnoreCase comparer; 10.1.0 keeps it.
public sealed class MimeTypesTests
{
	[Theory]
	[InlineData("file.json", "application/json")]
	[InlineData("archive.tar.gz", "application/x-gzip")]
	[InlineData(".txt", "text/plain")]
	[InlineData(" .txt", "text/plain")]
	[InlineData("C:\\dir.v1\\sub/archive.zip", "application/x-zip-compressed")]
	[InlineData("/var/www/index.html", "text/html")]
	[InlineData("FILE.PDF", "application/pdf")]
	[InlineData("photo.JpG", "image/jpeg")]
	public void GetMimeType_KnownExtension_ReturnsMapping(string path, string expected) =>
		Assert.Equal(expected, MimeTypes.GetMimeType(path));

	[Theory]
	[InlineData("file.unknownext")]
	[InlineData("README")]
	[InlineData("file.")]
	[InlineData(".")]
	[InlineData("dir.json/file")]
	[InlineData("dir.json\\file")]
	[InlineData("file.json?x=1")]
	[InlineData("")]
	[InlineData("   ")]
	public void GetMimeType_NoKnownExtension_ReturnsNull(string path) =>
		Assert.Null(MimeTypes.GetMimeType(path));

	[Fact]
	public void GetMimeType_Null_ReturnsNullWithoutThrowing() =>
		Assert.Null(MimeTypes.GetMimeType(null!));

	[Theory]
	[InlineData("file.json", "application/json")]
	[InlineData("C:\\dir.v1\\sub/archive.zip", "application/x-zip-compressed")]
	[InlineData("FILE.PDF", "application/pdf")]
	public void TryGetMimeType_KnownExtension_ReturnsTrueAndMapping(string path, string expected)
	{
		Assert.True(MimeTypes.TryGetMimeType(path.AsSpan(), out string? mimeType));
		Assert.Equal(expected, mimeType);
	}

	[Theory]
	[InlineData("README")]
	[InlineData("file.")]
	[InlineData("dir.json/file")]
	[InlineData("")]
	public void TryGetMimeType_NoKnownExtension_ReturnsFalseAndNull(string path)
	{
		Assert.False(MimeTypes.TryGetMimeType(path.AsSpan(), out string? mimeType));
		Assert.Null(mimeType);
	}

	[Fact]
	public void TryGetMimeType_DoesNotAllocate()
	{
		ReadOnlySpan<char> path = "C:\\files\\REPORT.Pdf";
		_ = MimeTypes.TryGetMimeType(path, out _);

		long before = GC.GetAllocatedBytesForCurrentThread();
		bool found = MimeTypes.TryGetMimeType(path, out string? mimeType);
		long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

		Assert.True(found);
		Assert.Equal("application/pdf", mimeType);
		Assert.Equal(0, allocated);
	}

	[Fact]
	public void Mappings_IsStableAndCaseInsensitive()
	{
		Assert.Same(MimeTypes.Mappings, MimeTypes.Mappings);
		Assert.Equal(381, MimeTypes.Mappings.Count);
		Assert.Equal("application/json", MimeTypes.Mappings[".json"]);
		Assert.Equal("application/json", MimeTypes.Mappings[".JSON"]);
		Assert.Same(StringComparer.OrdinalIgnoreCase, MimeTypes.Mappings.Comparer);
	}
}
