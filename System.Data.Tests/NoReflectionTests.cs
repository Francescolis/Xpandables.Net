namespace System.Data.Tests;

/// <summary>
/// Xpandables.Data is AOT by generation (System.Data D4): no member looked up by name, no suppressed trimming warning,
/// no <c>[Obsolete]</c> member. Reading the members an expression tree carries is not a lookup and stays.
/// </summary>
public sealed class NoReflectionTests
{
	[Theory]
	[InlineData("GetProperty(")]
	[InlineData("GetMethod(")]
	[InlineData("MethodInvoker")]
	[InlineData("UnconditionalSuppressMessage")]
	[InlineData("[Obsolete")]
	public void LibrarySources_DoNotContain(string token)
	{
		string library = Path.GetFullPath(Path.Combine(SqlGoldenTests.TestsSourceDirectory(), "..", "System.Data"));
		string separator = Path.DirectorySeparatorChar.ToString();
		string[] offenders = [.. Directory.EnumerateFiles(library, "*.cs", SearchOption.AllDirectories)
			.Where(path => !path.Contains($"{separator}obj{separator}", StringComparison.Ordinal)
				&& !path.Contains($"{separator}bin{separator}", StringComparison.Ordinal))
			.Where(path => File.ReadLines(path).Any(line =>
				!line.TrimStart().StartsWith("//", StringComparison.Ordinal) && line.Contains(token, StringComparison.Ordinal)))
			.Select(path => Path.GetFileName(path))];

		Assert.True(Directory.Exists(library), library);
		Assert.True(offenders.Length == 0, $"{token} in {string.Join(", ", offenders)}");
	}
}
