using System.Optionals;

namespace System.Net.Tests;

/// <summary>
/// An optional's asynchronous members return a <see cref="ValueTask{TResult}"/>, without allocating when the delegate's
/// task has already completed; enumerating an optional allocates nothing.
/// </summary>
public sealed class OptionalPassTests
{
	private static readonly Task<string> Text = Task.FromResult("two");
	private static readonly Task<Optional<string>> SomeText = Task.FromResult(Optional.Some("two"));

	private static async Task<long> LeastCostAsync(Func<ValueTask<Optional<string>>> run)
	{
		long least = long.MaxValue;
		for (int round = 0; round < 5; round++)
		{
			long before = GC.GetAllocatedBytesForCurrentThread();
			ValueTask<Optional<string>> pending = run();
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
			Assert.True(pending.IsCompletedSuccessfully);
			Assert.Equal("two", (await pending).Value);
		}

		return least;
	}

	[Fact]
	public async Task BindAsync_OfACompletedTask_AllocatesNothing()
	{
		Optional<int> one = Optional.Some(1);

		Assert.Equal(0, await LeastCostAsync(() => one.BindAsync(static _ => Text)));
		Assert.Equal(0, await LeastCostAsync(() => one.BindAsync(static _ => SomeText)));
	}

	[Fact] // a reference type: measured, a value-type T allocates in the first, unoptimized tier of the JIT (the benchmark measures the optimized code)
	public async Task Chain_OfCompletedTasks_AllocatesNothing()
	{
		Optional<string> one = Optional.Some("one");

		Assert.Equal(0, await LeastCostAsync(() => one.MapAsync(static _ => Text).BindAsync(static _ => Text)));
	}

	[Fact]
	public async Task AsynchronousDelegates_AreAwaited()
	{
		Optional<string> result = await Optional.Some(1)
			.MapAsync(static async value => { await Task.Yield(); return value + 1; })
			.BindAsync(static async value => { await Task.Yield(); return value.ToString(Globalization.CultureInfo.InvariantCulture); })
			.EmptyAsync(static () => Task.FromResult("none"));

		Assert.Equal("2", result.Value);
		Assert.Equal("none", (await Optional.Empty<string>().EmptyAsync(static () => Task.FromResult("none"))).Value);
	}

	[Fact]
	public async Task DelegateException_SurfacesWhenAwaited()
	{
		ValueTask<Optional<int>> pending = Optional.Some(1).MapAsync((Func<int, Task<int>>)(static _ => throw new InvalidOperationException("boom")));

		await Assert.ThrowsAsync<InvalidOperationException>(async () => await pending);
	}

	[Fact]
	public void ValueTaskReceivers_CheckTheirArguments()
	{
		ValueTask<Optional<int>> some = new(Optional.Some(1));

		Assert.Throws<ArgumentNullException>(() => some.MapAsync((Func<int, Task<int>>)null!));
		Assert.Throws<ArgumentNullException>(() => some.BindAsync((Func<int, Task<string>>)null!));
		Assert.Throws<ArgumentNullException>(() => some.EmptyAsync((Func<Task<int>>)null!));
		Assert.Throws<ArgumentNullException>(() => some.SelectAsync((Func<int, Task<string>>)null!));
		Assert.Throws<ArgumentNullException>(() => some.SelectManyAsync((Func<int, Task<Optional<string>>>)null!, (Func<int, string, Task<string>>)null!));
	}

	[Fact]
	public async Task TaskReceivers_Chain()
	{
		Optional<string> result = await Task.FromResult(Optional.Some(1))
			.MapAsync(static value => Task.FromResult(value + 1))
			.SelectAsync(static value => Task.FromResult(value.ToString(Globalization.CultureInfo.InvariantCulture)));

		Assert.Equal("2", result.Value);
	}

	[Fact]
	public void Enumeration_AllocatesNothing()
	{
		Optional<int> one = Optional.Some(1);
		int sum = 0;
		foreach (int value in one)
		{
			sum += value;
		}

		long least = long.MaxValue;
		for (int round = 0; round < 5; round++)
		{
			long before = GC.GetAllocatedBytesForCurrentThread();
			foreach (int value in one)
			{
				sum += value;
			}

			foreach (int value in Optional.Empty<int>())
			{
				sum += value;
			}

			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
		}

		Assert.Equal(0, least);
		Assert.Equal(6, sum);
	}
}
