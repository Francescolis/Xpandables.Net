#nullable enable

namespace System.AsyncPaged.Tests;

/// <summary>
/// A consumer with nullable reference types uses the extensions of a sequence of nullable elements: the project compiles
/// CS8714 (a nullable type argument for a <c>notnull</c> constraint) as an error, so a constraint on the extension block
/// fails this build.
/// </summary>
public sealed class NullableConsumerTests
{
	[Fact]
	public async Task NullableElements_UseArgumentTypeAndConfigureAwait()
	{
		IAsyncPagedEnumerable<string?> strings = new string?[] { "a", null }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
		IAsyncPagedEnumerable<int?> numbers = new int?[] { 1, null }.ToAsyncEnumerable().ToAsyncPagedEnumerable();

		var read = new List<object?>();
		await foreach (string? item in strings.ConfigureAwait(false))
		{
			read.Add(item);
		}

		await foreach (int? item in numbers.ConfigureAwait(false))
		{
			read.Add(item);
		}

		Assert.Equal((typeof(string), typeof(int?)), (strings.ArgumentType, numbers.ArgumentType));
		Assert.Equal(new object?[] { "a", null, 1, null }, read);
	}
}
