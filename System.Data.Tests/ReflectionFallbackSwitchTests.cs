namespace System.Data.Tests.FeatureSwitches;

using System.Reflection;

/// <summary>
/// The feature switch of the reflection fallback: read from <see cref="AppContext"/>, enabled unless turned off.
/// </summary>
public sealed class ReflectionFallbackSwitchTests
{
	[Fact]
	public void Switch_IsEnabledByDefault_AndFollowsAppContext()
	{
		Type type = typeof(System.Data.DataQueryArgs).Assembly.GetType("System.Data.ReflectionFallback", throwOnError: true)!;
		PropertyInfo isSupported = type.GetProperty("IsSupported", BindingFlags.Static | BindingFlags.NonPublic)!;
		Assert.Equal("Xpandables.Data.ReflectionFallback.IsSupported", type.GetField("SwitchName", BindingFlags.Static | BindingFlags.NonPublic)!.GetRawConstantValue());

		Assert.True((bool)isSupported.GetValue(null)!);

		try
		{
			AppContext.SetSwitch("Xpandables.Data.ReflectionFallback.IsSupported", false);
			Assert.False((bool)isSupported.GetValue(null)!);
		}
		finally
		{
			AppContext.SetSwitch("Xpandables.Data.ReflectionFallback.IsSupported", true);
		}
	}
}
