using System.Optionals;
using System.Results;

namespace System.Net.Tests;

/// <summary>
/// Every asynchronous public method of the library checks its arguments at the call: a null argument throws
/// <see cref="ArgumentNullException"/> before any task is returned, rather than faulting the returned task.
/// </summary>
public sealed class AsyncArgumentValidationTests
{
	private static readonly Task<Optional<int>> Some = Task.FromResult(Optional.Some(1));

	public static TheoryData<string, Action> Calls => new()
	{
		{ "Optional.MapAsync(Func<T, Task<T>>)", () => _ = Optional.Some(1).MapAsync((Func<int, Task<int>>)null!) },
		{ "Optional.MapAsync(Func<T, Task<Optional<T>>>)", () => _ = Optional.Some(1).MapAsync((Func<int, Task<Optional<int>>>)null!) },
		{ "Optional.MapAsync(Func<T, Task>)", () => _ = Optional.Some(1).MapAsync((Func<int, Task>)null!) },
		{ "Optional.MapAsync(Func<Task>)", () => _ = Optional.Some(1).MapAsync((Func<Task>)null!) },
		{ "Optional.BindAsync(Func<T, Task<TU>>)", () => _ = Optional.Some(1).BindAsync((Func<int, Task<string>>)null!) },
		{ "Optional.BindAsync(Func<T, Task<Optional<TU>>>)", () => _ = Optional.Some(1).BindAsync((Func<int, Task<Optional<string>>>)null!) },
		{ "Optional.EmptyAsync(Func<Task<T>>)", () => _ = Optional.Some(1).EmptyAsync((Func<Task<int>>)null!) },
		{ "Optional.EmptyAsync(Func<Task<Optional<T>>>)", () => _ = Optional.Some(1).EmptyAsync((Func<Task<Optional<int>>>)null!) },
		{ "Optional.EmptyAsync(Func<Task>)", () => _ = Optional.Some(1).EmptyAsync((Func<Task>)null!) },
		{ "SelectAsync", () => _ = Some.SelectAsync((Func<int, Task<string>>)null!) },
		{ "SelectManyAsync", () => _ = Some.SelectManyAsync((Func<int, Task<Optional<string>>>)null!) },
		{ "SelectManyAsync(resultSelector)", () => _ = Some.SelectManyAsync((Func<int, Task<Optional<string>>>)null!, (Func<int, string, Task<string>>)null!) },
		{ "Task.MapAsync(Func<T, Task<T>>)", () => _ = Some.MapAsync((Func<int, Task<int>>)null!) },
		{ "Task.MapAsync(Func<T, Task<Optional<T>>>)", () => _ = Some.MapAsync((Func<int, Task<Optional<int>>>)null!) },
		{ "Task.MapAsync(Func<T, Task>)", () => _ = Some.MapAsync((Func<int, Task>)null!) },
		{ "Task.BindAsync(Func<T, Task<TU>>)", () => _ = Some.BindAsync((Func<int, Task<string>>)null!) },
		{ "Task.BindAsync(Func<T, Task<Optional<TU>>>)", () => _ = Some.BindAsync((Func<int, Task<Optional<string>>>)null!) },
		{ "Task.EmptyAsync(Func<Task<T>>)", () => _ = Some.EmptyAsync((Func<Task<int>>)null!) },
		{ "Task.EmptyAsync(Func<Task<Optional<T>>>)", () => _ = Some.EmptyAsync((Func<Task<Optional<int>>>)null!) },
		{ "Task.EmptyAsync(Func<Task>)", () => _ = Some.EmptyAsync((Func<Task>)null!) },
		{ "FirstOrEmptyAsync", () => _ = ((IAsyncEnumerable<int>)null!).FirstOrEmptyAsync() },
		{ "FirstOrEmptyAsync(predicate)", () => _ = AsyncEnumerable.Range(0, 1).FirstOrEmptyAsync(null!) },
		{ "TryAsync(Task)", () => _ = ((Task)null!).TryAsync() },
		{ "TryAsync(Task<TValue>)", () => _ = ((Task<int>)null!).TryAsync() },
	};

	[Theory] // final review M7 (owner: fix in this batch)
	[MemberData(nameof(Calls))]
	public void NullArgument_ThrowsAtTheCall(string method, Action call)
	{
		Assert.NotNull(method);
		Assert.Throws<ArgumentNullException>(call);
	}
}
