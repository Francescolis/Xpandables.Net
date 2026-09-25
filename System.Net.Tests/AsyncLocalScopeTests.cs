namespace System.Net.Tests;

public sealed class AsyncLocalScopeTests
{
	[Fact]
	public void RequestScopeAccessor_NestedScopes_RestoreThePreviousProvider()
	{
		StubServiceProvider outer = new();
		StubServiceProvider inner = new();

		using (RequestScopeAccessor.BeginScope(outer))
		{
			using (RequestScopeAccessor.BeginScope(inner))
			{
				Assert.Same(inner, RequestScopeAccessor.Current);
			}

			Assert.Same(outer, RequestScopeAccessor.Current);
		}

		Assert.Null(RequestScopeAccessor.Current);
	}

	[Fact]
	public void RequestScopeAccessor_SecondDispose_DoesNotClobberALaterScope()
	{
		StubServiceProvider first = new();
		StubServiceProvider later = new();

		IDisposable scope = RequestScopeAccessor.BeginScope(first);
		scope.Dispose();
		using (RequestScopeAccessor.BeginScope(later))
		{
			scope.Dispose();

			Assert.Same(later, RequestScopeAccessor.Current);
		}
	}

	[Fact]
	public void CorrelationScope_NestedScopes_RestoreThePreviousContextThenDefault()
	{
		AsyncLocalCorrelationContextAccessor accessor = new();
		CorrelationContext outer = new() { CorrelationId = "outer" };
		CorrelationContext inner = new() { CorrelationId = "inner", CausationId = "outer" };

		using (accessor.BeginScope(outer))
		{
			using (accessor.BeginScope(inner))
			{
				Assert.Equal(inner, accessor.Current);
			}

			Assert.Equal(outer, accessor.Current);
		}

		Assert.Equal(default, accessor.Current);
	}

	[Fact]
	public void CorrelationScope_SecondDispose_DoesNotClobberALaterScope()
	{
		AsyncLocalCorrelationContextAccessor accessor = new();
		CorrelationContext later = new() { CorrelationId = "later" };

		IDisposable scope = accessor.BeginScope(new CorrelationContext { CorrelationId = "first" });
		scope.Dispose();
		using (accessor.BeginScope(later))
		{
			scope.Dispose();

			Assert.Equal(later, accessor.Current);
		}
	}

	[Fact]
	public void CorrelationScope_OtherAccessor_Throws()
	{
		ICorrelationContextAccessor accessor = new StubCorrelationContextAccessor();

		Assert.Throws<InvalidOperationException>(() => accessor.BeginScope(default));
	}

	private sealed class StubServiceProvider : IServiceProvider
	{
		public object? GetService(Type serviceType) => null;
	}

	private sealed class StubCorrelationContextAccessor : ICorrelationContextAccessor
	{
		public CorrelationContext Current => default;
	}
}
