using System.Reflection;

namespace System.Events.Tests.Support;

/// <summary>Builds an interface stub whose calls go to one handler (method → result); tests only.</summary>
internal static class Stub
{
	public static T Of<T>(Func<MethodInfo, object?[]?, object?> handler) where T : class
	{
		T proxy = DispatchProxy.Create<T, StubProxy>();
		((StubProxy)(object)proxy).Handler = handler;
		return proxy;
	}
}

#pragma warning disable CA1852 // DispatchProxy requires a non-sealed proxy type.
internal class StubProxy : DispatchProxy
#pragma warning restore CA1852
{
	public Func<MethodInfo, object?[]?, object?> Handler { get; set; } = (method, _) => throw new NotSupportedException(method.Name);

	protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Handler(targetMethod!, args);
}
