namespace System.Handlers.Tests.FeatureSwitches;

using System.Reflection;

/// <summary>
/// The feature switch of the reflection fallback: read from <see cref="AppContext"/>, enabled unless turned off.
/// </summary>
public sealed class ReflectionFallbackSwitchTests
{
	[Fact]
	public void Switch_IsEnabledByDefault_AndFollowsAppContext()
	{
		Type type = typeof(System.Handlers.IMediator).Assembly.GetType("System.Handlers.ReflectionFallback", throwOnError: true)!;
		PropertyInfo isSupported = type.GetProperty("IsSupported", BindingFlags.Static | BindingFlags.NonPublic)!;
		Assert.Equal("Xpandables.Handlers.ReflectionFallback.IsSupported", type.GetField("SwitchName", BindingFlags.Static | BindingFlags.NonPublic)!.GetRawConstantValue());

		Assert.True((bool)isSupported.GetValue(null)!);

		try
		{
			AppContext.SetSwitch("Xpandables.Handlers.ReflectionFallback.IsSupported", false);
			Assert.False((bool)isSupported.GetValue(null)!);
		}
		finally
		{
			AppContext.SetSwitch("Xpandables.Handlers.ReflectionFallback.IsSupported", true);
		}
	}
}
