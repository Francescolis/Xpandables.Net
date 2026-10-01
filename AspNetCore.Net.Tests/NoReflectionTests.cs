using System.Runtime.CompilerServices;

namespace AspNetCore.Net.Tests;

/// <summary>Xpandables.AspNetCore.Net is AOT by generation (A1): the tokens below never appear in its sources.</summary>
public sealed class NoReflectionTests
{
	[Theory]
	[InlineData("ExportOptions")]
	[InlineData("IUseServiceExport")]
	[InlineData("UseXServices(")]
	[InlineData("JsonSerializerOptions.Default")]
	[InlineData("Justification = \"<Pending>\"")]
	[InlineData("Microsoft.AspNetCore.Mvc.ModelBinding")]
	[InlineData("IActionResult")]
	[InlineData("MvcOptions")]
	[InlineData("Mvc.JsonOptions")]
	[InlineData("GetTypes()")]
	[InlineData("Assembly.GetCallingAssembly")]
	[InlineData("Activator.CreateInstance")]
	[InlineData("RequiresUnreferencedCode")]
	[InlineData("RequiresDynamicCode")]
	[InlineData("RequiresAssemblyFiles")]
	[InlineData("MakeGenericType")]
	[InlineData("[Obsolete")]
	public void LibrarySources_DoNotContain(string token)
	{
		string library = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", "AspNetCore.Net"));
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
