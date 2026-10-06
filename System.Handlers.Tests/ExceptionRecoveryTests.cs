using System.Net;
using System.Runtime.CompilerServices;

namespace System.Handlers.Tests;

public sealed class ExceptionRecoveryTests
{
	[Fact]
	public async Task CancelledToken_IsNotRoutedToTheHandler_ForEveryShape()
	{
		using var cts = new CancellationTokenSource();
		await cts.CancelAsync();
		CancellationToken token = cts.Token;

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
			new ExceptionBehavior<RecoveryCommand>(new RecoveryCommandHandler())
				.HandleAsync(new RecoveryCommand(), () => throw new OperationCanceledException(token), token).AsTask());
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
			new ExceptionBehavior<RecoveryQuery, string>(new RecoveryFallback("fallback"))
				.HandleAsync(new RecoveryQuery(), () => throw new OperationCanceledException(token), token).AsTask());
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
			new StreamExceptionBehavior<RecoveryStream, string>(new RecoveryFallback("fallback"))
				.HandleAsync(new RecoveryStream(), () => Failing<string>(new OperationCanceledException(token)), token).ToListAsync().AsTask());
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
			new PagedExceptionBehavior<RecoveryPaged, string>(new RecoveryFallback("fallback"))
				.HandleAsync(new RecoveryPaged(), () => Paged(Failing<string>(new OperationCanceledException(token))), token).ToListAsync().AsTask());
	}

	[Fact]
	public async Task OtherCancellation_IsRoutedToTheHandler()
	{
		var handler = new RecoveryFallback("fallback");

		string response = await new ExceptionBehavior<RecoveryQuery, string>(handler)
			.HandleAsync(new RecoveryQuery(), () => throw new OperationCanceledException("timeout"));
		List<string> items = await new StreamExceptionBehavior<RecoveryStream, string>(handler)
			.HandleAsync(new RecoveryStream(), () => Failing<string>(new OperationCanceledException("timeout"))).ToListAsync();

		Assert.Equal("fallback", response);
		Assert.Equal(["fallback"], items);
	}

	[Fact]
	public async Task HandlerRethrow_PropagatesTheHandlerException()
	{
		var behavior = new ExceptionBehavior<RecoveryQuery, string>(new RecoveryTranslator());

		KeyNotFoundException exception = await Assert.ThrowsAsync<KeyNotFoundException>(() =>
			behavior.HandleAsync(new RecoveryQuery(), () => throw new InvalidOperationException("original")).AsTask());

		Assert.Equal(HttpStatusCode.NotFound, exception.GetHttpStatusCode());
	}

	[Fact]
	public async Task HandlerRethrowsOriginal_KeepsTheOriginalStack()
	{
		var behavior = new ExceptionBehavior<RecoveryQuery, string>(new RecoveryRethrower());

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
			behavior.HandleAsync(new RecoveryQuery(), ThrowFromTheSource).AsTask());

		Assert.Contains(nameof(ThrowFromTheSource), exception.StackTrace, StringComparison.Ordinal);
	}

	[Fact]
	public async Task NoHandler_RethrowKeepsTheStack_ForStreamAndPaged()
	{
		InvalidOperationException stream = await Assert.ThrowsAsync<InvalidOperationException>(() =>
			new StreamExceptionBehavior<RecoveryStream, string>()
				.HandleAsync(new RecoveryStream(), () => FailingSource<string>()).ToListAsync().AsTask());
		InvalidOperationException paged = await Assert.ThrowsAsync<InvalidOperationException>(() =>
			new PagedExceptionBehavior<RecoveryPaged, string>()
				.HandleAsync(new RecoveryPaged(), () => Paged(FailingSource<string>())).ToListAsync().AsTask());

		Assert.Contains(nameof(FailingSource), stream.StackTrace, StringComparison.Ordinal);
		Assert.Contains(nameof(FailingSource), paged.StackTrace, StringComparison.Ordinal);
	}

	[Fact]
	public async Task ArgumentNullException_IsRoutedToTheHandler()
	{
		string response = await new ExceptionBehavior<RecoveryQuery, string>(new RecoveryFallback("fallback"))
			.HandleAsync(new RecoveryQuery(), () => throw new ArgumentNullException("value"));

		Assert.Equal("fallback", response);
	}

	[Fact]
	public async Task GetAsyncEnumeratorFailure_IsRecovered_ForStreamAndPaged()
	{
		var handler = new RecoveryFallback("fallback");

		List<string> stream = await new StreamExceptionBehavior<RecoveryStream, string>(handler)
			.HandleAsync(new RecoveryStream(), () => new ThrowingOnEnumeration<string>()).ToListAsync();
		List<string> paged = await new PagedExceptionBehavior<RecoveryPaged, string>(handler)
			.HandleAsync(new RecoveryPaged(), () => Paged(new ThrowingOnEnumeration<string>())).ToListAsync();

		Assert.Equal(["fallback"], stream);
		Assert.Equal(["fallback"], paged);
	}

	[Fact]
	public void StreamAndPaged_WithoutExceptionHandler_PassThrough()
	{
		IAsyncPagedEnumerable<string> source = Paged(Items());

		Assert.Throws<InvalidOperationException>(() =>
			new StreamExceptionBehavior<RecoveryStream, string>().HandleAsync(new RecoveryStream(), () => throw new InvalidOperationException("call")));
		Assert.Throws<InvalidOperationException>(() =>
			new PagedExceptionBehavior<RecoveryPaged, string>().HandleAsync(new RecoveryPaged(), () => throw new InvalidOperationException("call")));
		Assert.Same(source, new PagedExceptionBehavior<RecoveryPaged, string>().HandleAsync(new RecoveryPaged(), () => source));
	}

	[Fact]
	public async Task PagedDispose_DisposesTheSourceOnce()
	{
		var log = new CoreLog();
		var source = new TrackingPagedEnumerable<string>(Paged(Items()), log);

		IAsyncPagedEnumerable<string> paged = new PagedExceptionBehavior<RecoveryPaged, string>(new RecoveryFallback("fallback"))
			.HandleAsync(new RecoveryPaged(), () => source);
		Assert.Equal(["a"], await paged.ToListAsync());
		await paged.DisposeAsync();
		await paged.WithStrategy(PaginationStrategy.PageAware).DisposeAsync();

		Assert.Equal(["DISPOSED"], log.Entries);
	}

	[Fact]
	public async Task PagedDispose_DisposesTheSource_WhenTheItemsFailToDispose()
	{
		var log = new CoreLog();
		var source = new TrackingPagedEnumerable<string>(Paged(FailingToDispose()), log);

		IAsyncPagedEnumerable<string> paged = new PagedExceptionBehavior<RecoveryPaged, string>(new RecoveryFallback("fallback"))
			.HandleAsync(new RecoveryPaged(), () => source);
		IAsyncPagedEnumerator<string> enumerator = paged.GetAsyncEnumerator();
		Assert.True(await enumerator.MoveNextAsync());

		await Assert.ThrowsAsync<InvalidOperationException>(() => paged.DisposeAsync().AsTask());

		Assert.Equal(["DISPOSED"], log.Entries);
	}

	private static FailingToDisposeItems FailingToDispose() => new();

	private sealed class FailingToDisposeItems : IAsyncEnumerable<string>, IAsyncEnumerator<string>
	{
		public string Current => "a";

		public IAsyncEnumerator<string> GetAsyncEnumerator(CancellationToken cancellationToken = default) => this;

		public ValueTask<bool> MoveNextAsync() => ValueTask.FromResult(true);

		public ValueTask DisposeAsync() => ValueTask.FromException(new InvalidOperationException("items disposal failed"));
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static ValueTask<string> ThrowFromTheSource() => throw new InvalidOperationException("original");

	private static async IAsyncEnumerable<T> Failing<T>(Exception exception)
	{
		await Task.Yield();
		if (exception is not null)
		{
			throw exception;
		}

		yield break;
	}

	private static async IAsyncEnumerable<T> FailingSource<T>()
	{
		await Task.Yield();
		ThrowInTheSource();
		yield break;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void ThrowInTheSource() => throw new InvalidOperationException("source failed");

	private static async IAsyncEnumerable<string> Items()
	{
		await Task.Yield();
		yield return "a";
	}

	private static IAsyncPagedEnumerable<T> Paged<T>(IAsyncEnumerable<T> items) =>
		AsyncPagedEnumerable.Create(items, _ => ValueTask.FromResult(Pagination.FromTotalCount(1)));

	private sealed class ThrowingOnEnumeration<T> : IAsyncEnumerable<T>
	{
		public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
			throw new InvalidOperationException("cannot enumerate");
	}
}

public sealed record RecoveryCommand : IRequest;

public sealed record RecoveryQuery : IRequest<string>;

public sealed record RecoveryStream : IStreamRequest<string>;

public sealed record RecoveryPaged : IStreamPagedRequest<string>;

public sealed class RecoveryCommandHandler : IRequestHandlerException<RecoveryCommand>
{
	public ValueTask HandleAsync(RecoveryCommand request, Exception exception, CancellationToken cancellationToken = default) =>
		ValueTask.CompletedTask;
}

public sealed class RecoveryFallback(string fallback) :
	IRequestHandlerException<RecoveryQuery, string>,
	IRequestHandlerException<RecoveryStream, string>,
	IRequestHandlerException<RecoveryPaged, string>
{
	public ValueTask<string> HandleAsync(RecoveryQuery request, Exception exception, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult(fallback);

	public ValueTask<string> HandleAsync(RecoveryStream request, Exception exception, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult(fallback);

	public ValueTask<string> HandleAsync(RecoveryPaged request, Exception exception, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult(fallback);
}

public sealed class RecoveryTranslator : IRequestHandlerException<RecoveryQuery, string>
{
	public ValueTask<string> HandleAsync(RecoveryQuery request, Exception exception, CancellationToken cancellationToken = default) =>
		throw new KeyNotFoundException("translated");
}

public sealed class RecoveryRethrower : IRequestHandlerException<RecoveryQuery, string>
{
	public ValueTask<string> HandleAsync(RecoveryQuery request, Exception exception, CancellationToken cancellationToken = default) =>
		throw exception;
}
