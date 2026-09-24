namespace AspNetCore.Net.Tests.FeatureSwitches;

using System.Reflection;

/// <summary>
/// The feature switch of the reflection fallback: read from <see cref="AppContext"/>, enabled unless turned off.
/// </summary>
public sealed class ReflectionFallbackSwitchTests
{
	[Fact]
	public void Switch_IsEnabledByDefault_AndFollowsAppContext()
	{
		Type type = typeof(Microsoft.AspNetCore.Http.ResultMiddleware).Assembly.GetType("Microsoft.AspNetCore.ReflectionFallback", throwOnError: true)!;
		PropertyInfo isSupported = type.GetProperty("IsSupported", BindingFlags.Static | BindingFlags.NonPublic)!;
		Assert.Equal("Xpandables.AspNetCore.Net.ReflectionFallback.IsSupported", type.GetField("SwitchName", BindingFlags.Static | BindingFlags.NonPublic)!.GetRawConstantValue());

		Assert.True((bool)isSupported.GetValue(null)!);

		try
		{
			AppContext.SetSwitch("Xpandables.AspNetCore.Net.ReflectionFallback.IsSupported", false);
			Assert.False((bool)isSupported.GetValue(null)!);
		}
		finally
		{
			AppContext.SetSwitch("Xpandables.AspNetCore.Net.ReflectionFallback.IsSupported", true);
		}
	}
}
