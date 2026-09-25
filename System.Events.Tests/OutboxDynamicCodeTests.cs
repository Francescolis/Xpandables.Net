using System.Diagnostics.CodeAnalysis;
using System.Events.Data;
using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>
/// The outbox claim filters over a joined row through typed predicates, which need no dynamic code: the outbox
/// store and its registrations are usable in a native AOT application.
/// </summary>
public sealed class OutboxDynamicCodeTests
{
	[Fact]
	public void TheOutboxStore_NeedsNoDynamicCode() =>
		Assert.Null(typeof(OutboxStore<>).GetCustomAttribute<RequiresDynamicCodeAttribute>());

	[Theory]
	[InlineData(nameof(IEventExtensions.AddXOutboxStore))]
	[InlineData(nameof(IEventExtensions.AddXAllEventStores))]
	public void TheOutboxRegistrations_NeedNoDynamicCode(string name)
	{
		MethodInfo[] methods = [.. typeof(IEventExtensions).GetMethods().Where(m => m.Name == name)];

		Assert.NotEmpty(methods);
		Assert.All(methods, method => Assert.Null(method.GetCustomAttribute<RequiresDynamicCodeAttribute>()));
	}
}
