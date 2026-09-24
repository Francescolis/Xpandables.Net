namespace System.Generators.Tests;

using System.Runtime.CompilerServices;
using VerifyTests;

internal static class ModuleInitializer
{
	/// <summary>Teaches Verify to snapshot a generator run: one file per generated source, plus the diagnostics.</summary>
	[ModuleInitializer]
	public static void Initialize() => VerifySourceGenerators.Initialize();
}
