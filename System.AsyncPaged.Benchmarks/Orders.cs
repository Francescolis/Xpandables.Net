using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace System.AsyncPaged.Benchmarks;

/// <summary>The item every benchmark reads, writes and parses.</summary>
public sealed record Order(Guid Id, string Customer, int Quantity, decimal Amount, DateTimeOffset CreatedOn);

/// <summary>The data the benchmarks share: the same items behind both sequence types.</summary>
public static class Orders
{
	/// <summary>Creates <paramref name="count"/> deterministic orders.</summary>
	public static Order[] Create(int count)
	{
		var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
		var orders = new Order[count];
		for (int i = 0; i < count; i++)
		{
			orders[i] = new Order(new Guid(i, 0, 0, new byte[8]), $"customer-{i % 100}", (i % 10) + 1, i * 1.25m,
				start.AddMinutes(i));
		}

		return orders;
	}

	/// <summary>
	/// The plain sequence. It completes synchronously, so the benchmarks measure the sequence types, not a source
	/// that waits.
	/// </summary>
	public static async IAsyncEnumerable<Order> Stream(Order[] orders,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		foreach (Order order in orders)
		{
			cancellationToken.ThrowIfCancellationRequested();
			yield return order;
		}

		await Task.CompletedTask.ConfigureAwait(false);
	}

	/// <summary>The paged sequence over the same items, with their count as pagination.</summary>
	public static IAsyncPagedEnumerable<Order> Paged(Order[] orders) =>
		Stream(orders).ToAsyncPagedEnumerable(orders.Length);
}

[JsonSerializable(typeof(Order))]
[JsonSerializable(typeof(Order[]))]
[JsonSerializable(typeof(IAsyncEnumerable<Order>))]
internal sealed partial class BenchJsonContext : JsonSerializerContext;
