using System.Runtime.CompilerServices;

namespace System.Validations.Tests;

/// <summary>No reflection, no reflection fallback, no unexplained suppression and no [Obsolete] in the library.</summary>
public sealed class NoReflectionTests
{
	[Theory]
	[InlineData("GetTypes()")]
	[InlineData("MakeGenericType")]
	[InlineData("TryValidateObject")]
	[InlineData("RequiresUnreferencedCode")]
	[InlineData("RequiresDynamicCode")]
	[InlineData("UnconditionalSuppressMessage")]
	[InlineData("<Pending>")]
	[InlineData("Assembly.GetCallingAssembly")]
	[InlineData("[Obsolete")]
	public void LibrarySources_DoNotContain(string token)
	{
		string library = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", "System.Validations"));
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

	private static string ThisFile([CallerFilePath] string path = "") => path;
}
