using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.UnitTests;

/// <summary>
/// An open generic type the container cannot register as an open generic is reported by the scanners,
/// instead of producing a closed registration over the type's own parameters that fails when the
/// provider is built.
/// </summary>
/// <remarks>This assembly holds the only such type, so no other test scans it.</remarks>
public sealed class OpenGenericScanTests
{
	[Fact]
	public void AddXPipelineBehaviors_RejectsAnOpenGenericBehaviorItCannotRegister()
	{
		ServiceCollection services = new();

		NotSupportedException exception = Assert.Throws<NotSupportedException>(() =>
			services.AddXPipelineBehaviors(typeof(OpenGenericScanTests).Assembly));

		Assert.Contains("WrappedRequestBehavior", exception.Message, StringComparison.Ordinal);
	}
}

public sealed record WrappedRequest<T>(T Value) : IRequest<string>;

public sealed class WrappedRequestBehavior<T> : IPipelineBehavior<WrappedRequest<T>, string>
{
	public ValueTask<string> HandleAsync(
		WrappedRequest<T> request, RequestHandler<string> nextHandler, CancellationToken cancellationToken = default) =>
		nextHandler();
}
