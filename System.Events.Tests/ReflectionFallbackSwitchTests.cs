namespace System.Events.Tests.FeatureSwitches;

using System.Reflection;

/// <summary>
/// The feature switch of the reflection fallback: read from <see cref="AppContext"/>, enabled unless turned off.
/// </summary>
public sealed class ReflectionFallbackSwitchTests
{
	[Fact]
	public void Switch_IsEnabledByDefault_AndFollowsAppContext()
	{
		Type type = typeof(System.Events.EventBase).Assembly.GetType("System.Events.ReflectionFallback", throwOnError: true)!;
		PropertyInfo isSupported = type.GetProperty("IsSupported", BindingFlags.Static | BindingFlags.NonPublic)!;
		Assert.Equal("Xpandables.Events.ReflectionFallback.IsSupported", type.GetField("SwitchName", BindingFlags.Static | BindingFlags.NonPublic)!.GetRawConstantValue());

		Assert.True((bool)isSupported.GetValue(null)!);

		try
		{
			AppContext.SetSwitch("Xpandables.Events.ReflectionFallback.IsSupported", false);
			Assert.False((bool)isSupported.GetValue(null)!);
		}
		finally
		{
			AppContext.SetSwitch("Xpandables.Events.ReflectionFallback.IsSupported", true);
		}
	}
}
