using System.Events.DomainEvents;

using BenchmarkDotNet.Attributes;

namespace System.Events.Benchmarks;

/// <summary>
/// An aggregate raising <see cref="Events"/> events then handing them over, and replaying a history of that size from
/// the list the aggregate store reads and from an array.
/// </summary>
[MemoryDiagnoser]
public class AggregateBenchmarks
{
	private readonly Guid _id = Guid.CreateVersion7();
	private List<IDomainEvent> _historyList = [];
	private IDomainEvent[] _historyArray = [];

	[Params(1, 10, 100)]
	public int Events { get; set; }

	[GlobalSetup]
	public void Setup()
	{
		_historyList = [.. Enumerable.Range(0, Events).Select(i => (IDomainEvent)new Deposited { StreamId = _id, StreamVersion = i, Amount = 1m })];
		_historyArray = [.. _historyList];
	}

	[Benchmark]
	public int RaiseAndDequeue()
	{
		var account = new Account();
		for (int i = 0; i < Events; i++)
		{
			account.Deposit(_id, 1m);
		}

		return account.DequeueUncommittedEvents().Count;
	}

	[Benchmark]
	public decimal ReplayFromList()
	{
		var account = new Account();
		account.LoadFromHistory(_historyList);
		return account.Balance;
	}

	[Benchmark]
	public decimal ReplayFromArray()
	{
		var account = new Account();
		account.LoadFromHistory(_historyArray);
		return account.Balance;
	}
}
