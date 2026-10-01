using System.Runtime.CompilerServices;

namespace System.Rests.Tests;

/// <summary>
/// Xpandables.Rests is AOT by generation (System.Rests R1): no attribute read by reflection, no assembly scanning, no
/// generic type built at run time, no [Obsolete] member.
/// </summary>
public sealed class NoReflectionTests
{
	[Theory]
	[InlineData("GetCustomAttribute")]
	[InlineData("MakeGenericType")]
	[InlineData("GetTypes()")]
	[InlineData("GetInterfaces()")]
	[InlineData("Assembly.GetCallingAssembly")]
	[InlineData("[Obsolete")]
	[InlineData("Justification = \"<Pending>\"")]
	public void LibrarySources_DoNotContain(string token)
	{
		string library = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", "System.Rests"));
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
