using System.Reflection;

namespace Social.Api.Tests;

/// <summary>The samples run on the packed 11.0.0 libraries, with the generators delivered by the packages.</summary>
public sealed class PackageConsumptionTests
{
	[Theory]
	[InlineData("Xpandables.Net")]
	[InlineData("Xpandables.AspNetCore.Net")]
	[InlineData("Xpandables.Events")]
	public void Library_IsTheReleasePackage(string assemblyName)
	{
		Assembly assembly = Assembly.Load(assemblyName);

		Assert.Equal(new Version(11, 0, 0, 0), assembly.GetName().Version);
	}
}
