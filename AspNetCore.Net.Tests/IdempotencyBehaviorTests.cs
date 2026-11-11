/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Data.Common;
using System.Handlers;
using System.Net;
using System.Results;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace AspNetCore.Net.Tests;

/// <summary>A5: an idempotent command commits once per key and scope, in its transaction; a concurrent duplicate is
/// 409.</summary>
public sealed class IdempotencyBehaviorTests
{
	private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 10, 12, 0, 0, TimeSpan.Zero));
	private readonly MemoryIdempotencyStore _store = new();
	private readonly RecordingUnitOfWork _unitOfWork = new();

	private IdempotencyBehavior<PayInvoice, Result<string>> Behavior() => Behavior<PayInvoice, Result<string>>();

	private IdempotencyBehavior<TRequest, TResponse> Behavior<TRequest, TResponse>()
		where TRequest : class, IRequest<TResponse>, IIdempotentRequest, IRequiresDataUnitOfWork
	{
		var json = new Microsoft.AspNetCore.Http.Json.JsonOptions();
		json.SerializerOptions.TypeInfoResolverChain.Insert(0, IdempotencyTestJsonContext.Default);
		return new(_unitOfWork, _store, Options.Create(json), Options.Create(new IdempotencyOptions()), _clock);
	}

	private static RequestHandler<Result<string>> Created(string value) =>
		() => ValueTask.FromResult(Result.Created(value));

	[Fact]
	public async Task SameKey_ReturnsTheStoredResponse_WithoutRunningTheHandler()
	{
		IdempotencyBehavior<PayInvoice, Result<string>> behavior = Behavior();
		int runs = 0;
		RequestHandler<Result<string>> handler = () =>
		{
			runs++;
			return ValueTask.FromResult(Result.Created("receipt-1"));
		};

		await behavior.HandleAsync(new PayInvoice("inv-1") { IdempotencyKey = "k1" }, handler);
		Result<string> replay = await behavior.HandleAsync(new PayInvoice("inv-1") { IdempotencyKey = "k1" }, handler);

		Assert.Equal(1, runs);
		Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
		Assert.Equal("receipt-1", replay.Value);
		Assert.True(_unitOfWork.Transactions[0].IsCommitted);
		Assert.True(_unitOfWork.Transactions[1].IsCommitted); // the replay commits its read
		IdempotencyEntry entry = Assert.Single(_store.Entries);
		Assert.Equal(201, entry.StatusCode);
		Assert.Equal(typeof(PayInvoice).FullName, entry.RequestName);
		Assert.Equal(_clock.GetUtcNow().UtcDateTime.AddHours(24), entry.ExpiresOn);
	}

	[Fact]
	public async Task FailedResult_IsNotStored_AndNotCommitted()
	{
		Result<string> failed = await Behavior().HandleAsync(
			new PayInvoice("inv-2") { IdempotencyKey = "k2" },
			() => ValueTask.FromResult(Result.Failure<string>(HttpStatusCode.UnprocessableContent)));

		Assert.Equal(HttpStatusCode.UnprocessableContent, failed.StatusCode);
		Assert.Empty(_store.Entries);
		Assert.False(_unitOfWork.Transactions[0].IsCommitted);
	}

	[Fact]
	public async Task SaveFailure_WithTheKeyTakenMeanwhile_RollsBackAndThrows409()
	{
		_store.FailSave = new InvalidOperationException("duplicate key");
		_store.TakeKeyOnFailure = true;

		ResultException conflict = await Assert.ThrowsAsync<ResultException>(async () =>
			await Behavior().HandleAsync(new PayInvoice("inv-3") { IdempotencyKey = "k3" }, Created("r")));

		Assert.Equal(HttpStatusCode.Conflict, conflict.Result.StatusCode);
		Assert.IsType<InvalidOperationException>(conflict.InnerException);
		Assert.True(_unitOfWork.Transactions[0].IsRolledBack);
	}

	[Fact]
	public async Task SaveFailure_WithTheKeyFree_Propagates()
	{
		_store.FailSave = new InvalidOperationException("disk full");

		InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
			await Behavior().HandleAsync(new PayInvoice("inv-4") { IdempotencyKey = "k4" }, Created("r")));

		Assert.Equal("disk full", failure.Message);
		Assert.True(_unitOfWork.Transactions[0].IsRolledBack);
	}

	[Fact] // the server already ended the transaction: its rollback throws, the 409 still surfaces
	public async Task SaveFailure_WithTheKeyTaken_AndARollbackThatThrows_StillThrows409()
	{
		InvalidOperationException saveFailure = new("deadlock victim");
		_store.FailSave = saveFailure;
		_store.TakeKeyOnFailure = true;
		_unitOfWork.FailRollback = new InvalidOperationException("This transaction has completed.");

		ResultException conflict = await Assert.ThrowsAsync<ResultException>(async () =>
			await Behavior().HandleAsync(new PayInvoice("inv-6") { IdempotencyKey = "k6" }, Created("r")));

		Assert.Equal(HttpStatusCode.Conflict, conflict.Result.StatusCode);
		Assert.Same(saveFailure, conflict.InnerException);
	}

	[Theory] // a non-generic Result serializes no value: replaying it would answer another body
	[InlineData(true)]
	[InlineData(false)]
	public async Task NonGenericResult_CarryingAValue_IsRefused_NothingStored_RolledBack(bool upcast)
	{
		RequestHandler<Result> handler = () =>
			ValueTask.FromResult(upcast ? Result.Created("receipt") : Result.Created().WithValue("receipt"));

		InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
			await Behavior<CancelInvoice, Result>().HandleAsync(new CancelInvoice { IdempotencyKey = "c1" }, handler));

		Assert.Contains(typeof(CancelInvoice).FullName!, refused.Message, StringComparison.Ordinal);
		Assert.Empty(_store.Entries);
		Assert.True(_unitOfWork.Transactions[0].IsRolledBack);
	}

	[Fact] // the declared type's metadata would drop what the subtype adds
	public async Task RuntimeSubtypeOfTheResponse_IsRefused_NothingStored_RolledBack()
	{
		RequestHandler<Receipt> handler = () =>
			ValueTask.FromResult<Receipt>(new SignedReceipt { Number = "n1", Signature = "s1" });

		InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
			await Behavior<IssueReceipt, Receipt>().HandleAsync(new IssueReceipt { IdempotencyKey = "r1" }, handler));

		Assert.Contains(typeof(IssueReceipt).FullName!, refused.Message, StringComparison.Ordinal);
		Assert.Empty(_store.Entries);
		Assert.True(_unitOfWork.Transactions[0].IsRolledBack);
	}

	[Fact]
	public async Task UnitOfWorkBehaviorInside_JoinsTheTransaction_ThatCommitsWithTheEntry()
	{
		var unitOfWork = new DataUnitOfWorkBehavior<PayInvoice, Result<string>>(_unitOfWork);
		PayInvoice request = new("inv-5") { IdempotencyKey = "k5" };

		await Behavior().HandleAsync(request, () => unitOfWork.HandleAsync(request, Created("r"), default));

		Assert.True(Assert.Single(_unitOfWork.Transactions).IsCommitted);
		Assert.Equal(1, _unitOfWork.Participants);
		Assert.Single(_store.Entries);
	}

	[Theory]
	[InlineData("")]
	[InlineData("has space")]
	[InlineData("clé")]
	[InlineData("\u007f")]
	public async Task InvalidKey_IsAValidationFailure_BeforeAnyTransaction(string key)
	{
		await Assert.ThrowsAsync<ValidationException>(async () =>
			await Behavior().HandleAsync(new PayInvoice("inv") { IdempotencyKey = key }, Created("r")));

		Assert.Empty(_unitOfWork.Transactions);
	}

	[Fact]
	public async Task TooLongKey_IsAValidationFailure()
	{
		await Assert.ThrowsAsync<ValidationException>(async () =>
			await Behavior().HandleAsync(
				new PayInvoice("inv") { IdempotencyKey = new string('k', IdempotencyOptions.MaxKeyLength + 1) },
				Created("r")));

		Assert.Empty(_unitOfWork.Transactions);
	}

	[Theory] // the bounds of the visible ASCII range, and the longest key (null)
	[InlineData("!")]
	[InlineData("~")]
	[InlineData(null)]
	public async Task KeyAtTheBounds_IsAccepted(string? key)
	{
		key ??= new string('k', IdempotencyOptions.MaxKeyLength);

		await Behavior().HandleAsync(new PayInvoice("inv") { IdempotencyKey = key }, Created("r"));

		Assert.Equal(key, Assert.Single(_store.Entries).Key);
	}

	[Fact]
	public async Task HandlerThrows_StoresNothing_AndRollsBack()
	{
		InvalidOperationException thrown = new("handler failed");

		InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
			await Behavior().HandleAsync(
				new PayInvoice("inv-7") { IdempotencyKey = "k7" },
				() => ValueTask.FromException<Result<string>>(thrown)));

		Assert.Same(thrown, failure);
		Assert.Empty(_store.Entries);
		Assert.True(_unitOfWork.Transactions[0].IsRolledBack);
	}

	[Fact] // a redirect is not a failure: it is stored with its status and committed
	public async Task RedirectResult_IsStoredWithItsStatus_AndCommitted()
	{
		await Behavior().HandleAsync(
			new PayInvoice("inv-8") { IdempotencyKey = "k8" },
			() => ValueTask.FromResult(Result.Success("/receipts/8", HttpStatusCode.Found)));

		Assert.Equal(302, Assert.Single(_store.Entries).StatusCode);
		Assert.True(_unitOfWork.Transactions[0].IsCommitted);
	}

	[Fact] // the commit may have happened: answering 409 would hide it
	public async Task CommitOutcomeUnknown_Propagates_NeverA409()
	{
		DataCommitOutcomeUnknownException lost = new("The connection was lost during the commit.");
		_unitOfWork.FailCommit = lost;

		DataCommitOutcomeUnknownException unknown = await Assert.ThrowsAsync<DataCommitOutcomeUnknownException>(
			async () => await Behavior().HandleAsync(new PayInvoice("inv-9") { IdempotencyKey = "k9" }, Created("r")));

		Assert.Same(lost, unknown);
	}

	[Fact] // a caller's transaction owns the outcome: the key is not read again in it
	public async Task SaveFailure_InsideAnOuterTransaction_PropagatesWithoutA409()
	{
		await using IDataTransaction outer = await _unitOfWork.BeginTransactionAsync();
		InvalidOperationException saveFailure = new("duplicate key");
		_store.FailSave = saveFailure;
		_store.TakeKeyOnFailure = true;

		InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
			await Behavior().HandleAsync(new PayInvoice("inv-10") { IdempotencyKey = "k10" }, Created("r")));

		Assert.Same(saveFailure, failure);
		Assert.Equal(1, _store.Finds);
	}

	[Fact] // a generic request is named without the versions of its arguments' assemblies
	public async Task GenericRequest_IsNamedByItsTypeString()
	{
		await SendAsync(new Nest<int> { IdempotencyKey = "g1" });

		Assert.Equal("AspNetCore.Net.Tests.Nest`1[System.Int32]", Assert.Single(_store.Entries).RequestName);
	}

	[Fact] // more than the 400 characters of the RequestName column
	public async Task RequestNameTooLong_IsRefused_BeforeAnyTransaction()
	{
		InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
			await SendAsync(new Nest<Nest<Nest<Nest<Nest<Nest<Nest<Nest<Nest<Nest<Nest<Nest<Nest<Nest<int>>>>>>>>>>>>>>
			{
				IdempotencyKey = "d1",
			}));

		Assert.Contains("400", refused.Message, StringComparison.Ordinal);
		Assert.Empty(_unitOfWork.Transactions);
	}

	[Fact] // the RequestName column holds ASCII
	public async Task RequestNameNotAscii_IsRefused_BeforeAnyTransaction()
	{
		InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
			await SendAsync(new Payé { IdempotencyKey = "e1" }));

		Assert.Contains(typeof(Payé).ToString(), refused.Message, StringComparison.Ordinal);
		Assert.Empty(_unitOfWork.Transactions);
	}

	[Fact] // a response request always stores its response: an entry without one cannot be replayed
	public async Task StoredEntryWithoutAResponse_ForAResponseRequest_Throws()
	{
		await _store.SaveAsync(
			new IdempotencyEntry
			{
				Key = "k11",
				RequestName = typeof(PayInvoice).ToString(),
				StatusCode = 200,
				CreatedOn = _clock.GetUtcNow().UtcDateTime,
				ExpiresOn = _clock.GetUtcNow().UtcDateTime.AddHours(1),
			},
			CancellationToken.None);

		InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
			await Behavior().HandleAsync(new PayInvoice("inv-11") { IdempotencyKey = "k11" }, Created("r")));

		Assert.Contains("k11", refused.Message, StringComparison.Ordinal);
		Assert.Contains(typeof(PayInvoice).ToString(), refused.Message, StringComparison.Ordinal);
	}

	[Theory] // the behavior reads the retention: registering it validates the options
	[InlineData(true)]
	[InlineData(false)]
	public void AddXIdempotencyBehavior_RefusesANonPositiveRetention(bool withResponse)
	{
		var services = new ServiceCollection();
		_ = withResponse
			? services.AddXIdempotencyBehavior<PayInvoice, Result<string>>()
			: services.AddXIdempotencyBehavior<ArchiveInvoice>();
		services.Configure<IdempotencyOptions>(options => options.Retention = TimeSpan.Zero);
		using ServiceProvider provider = services.BuildServiceProvider();

		Assert.Throws<OptionsValidationException>(() =>
			provider.GetRequiredService<IOptions<IdempotencyOptions>>().Value);
	}

	private async Task<Result<string>> SendAsync<TRequest>(TRequest request)
		where TRequest : class, IRequest<Result<string>>, IIdempotentRequest, IRequiresDataUnitOfWork =>
		await Behavior<TRequest, Result<string>>().HandleAsync(request, Created("r"));

	[Fact]
	public async Task VoidRequest_RunsOncePerKey()
	{
		var behavior = new IdempotencyBehavior<ArchiveInvoice>(
			_unitOfWork, _store, Options.Create(new IdempotencyOptions()), _clock);
		int runs = 0;
		RequestHandler handler = () =>
		{
			runs++;
			return ValueTask.CompletedTask;
		};

		await behavior.HandleAsync(new ArchiveInvoice { IdempotencyKey = "a1" }, handler);
		await behavior.HandleAsync(new ArchiveInvoice { IdempotencyKey = "a1" }, handler);

		Assert.Equal(1, runs);
		Assert.Null(Assert.Single(_store.Entries).ResponseJson);
	}

	private IdempotencyBehavior<ArchiveInvoice> VoidBehavior() =>
		new(_unitOfWork, _store, Options.Create(new IdempotencyOptions()), _clock);

	[Fact] // a keyed descriptor throws on ImplementationType: the scan of the options' validator skips it
	public void AddXIdempotencyBehavior_AfterAKeyedService_Registers()
	{
		var services = new ServiceCollection();
		services.AddKeyedSingleton<object>("first", new object());

		services.AddXIdempotencyBehavior<PayInvoice, Result<string>>();
		services.AddXIdempotencyBehavior<ArchiveInvoice>();

		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IValidateOptions<IdempotencyOptions>));
	}

	[Fact] // a keyed descriptor throws on ImplementationInstance: the scan of the setters skips it
	public void AddXIdempotencyKey_AfterAKeyedService_Registers()
	{
		var services = new ServiceCollection();
		services.AddKeyedSingleton<object>("first", new object());

		services.AddXIdempotencyKey<PayInvoice>((request, key) => request with { IdempotencyKey = key });
		services.AddXIdempotencyKey<PayInvoice>((request, key) => request with { IdempotencyKey = key });

		Assert.Single(services, descriptor =>
			!descriptor.IsKeyedService && descriptor.ServiceType.Name == "IdempotencyKeySetter");
	}

	[Fact] // a replay is a success: the caller's transaction stays committable
	public async Task Replay_InsideAnOuterTransaction_LeavesTheOuterCommittable()
	{
		await Behavior().HandleAsync(new PayInvoice("inv-12") { IdempotencyKey = "k12" }, Created("first"));
		await using IDataTransaction outer = await _unitOfWork.BeginTransactionAsync();

		Result<string> replay =
			await Behavior().HandleAsync(new PayInvoice("inv-12") { IdempotencyKey = "k12" }, Created("second"));

		Assert.Equal("first", replay.Value);
		Assert.False(((RecordingTransaction)outer).IsRollbackOnly);
	}

	[Fact] // a replay is a success: the caller's transaction stays committable
	public async Task VoidReplay_InsideAnOuterTransaction_LeavesTheOuterCommittable()
	{
		await VoidBehavior().HandleAsync(new ArchiveInvoice { IdempotencyKey = "a12" }, () => ValueTask.CompletedTask);
		await using IDataTransaction outer = await _unitOfWork.BeginTransactionAsync();

		await VoidBehavior().HandleAsync(new ArchiveInvoice { IdempotencyKey = "a12" }, () => ValueTask.CompletedTask);

		Assert.False(((RecordingTransaction)outer).IsRollbackOnly);
	}

	[Fact] // a concurrent duplicate whose handler fails on its own write (a natural unique key) is still the 409
	public async Task HandlerWriteConflict_WithTheKeyTakenMeanwhile_Is409()
	{
		InvalidOperationException writeFailure = new("duplicate order number");
		RequestHandler<Result<string>> handler = async () =>
		{
			await _store.SaveAsync(Winner("k13", typeof(PayInvoice)), CancellationToken.None);
			throw writeFailure;
		};

		ResultException conflict = await Assert.ThrowsAsync<ResultException>(async () =>
			await Behavior().HandleAsync(new PayInvoice("inv-13") { IdempotencyKey = "k13" }, handler));

		Assert.Equal(HttpStatusCode.Conflict, conflict.Result.StatusCode);
		Assert.Same(writeFailure, conflict.InnerException);
		Assert.True(_unitOfWork.Transactions[0].IsRolledBack);
	}

	[Fact] // a concurrent duplicate whose handler fails on its own write (a natural unique key) is still the 409
	public async Task VoidHandlerWriteConflict_WithTheKeyTakenMeanwhile_Is409()
	{
		InvalidOperationException writeFailure = new("duplicate archive");
		RequestHandler handler = async () =>
		{
			await _store.SaveAsync(Winner("a13", typeof(ArchiveInvoice)), CancellationToken.None);
			throw writeFailure;
		};

		ResultException conflict = await Assert.ThrowsAsync<ResultException>(async () =>
			await VoidBehavior().HandleAsync(new ArchiveInvoice { IdempotencyKey = "a13" }, handler));

		Assert.Equal(HttpStatusCode.Conflict, conflict.Result.StatusCode);
		Assert.Same(writeFailure, conflict.InnerException);
	}

	[Fact]
	public async Task SameKey_DifferentScope_RunsTheHandlerAgain()
	{
		int runs = 0;
		RequestHandler<Result<string>> handler = () => ValueTask.FromResult(Result.Created($"receipt {++runs}"));
		IdempotencyBehavior<ScopedPayment, Result<string>> behavior = Behavior<ScopedPayment, Result<string>>();

		Result<string> ada = await behavior.HandleAsync(
			new ScopedPayment { IdempotencyKey = "s1", IdempotencyScope = "tenant-a" }, handler);
		Result<string> bob = await behavior.HandleAsync(
			new ScopedPayment { IdempotencyKey = "s1", IdempotencyScope = "tenant-b" }, handler);

		Assert.Equal(2, runs);
		Assert.Equal("receipt 1", ada.Value);
		Assert.Equal("receipt 2", bob.Value);
		Assert.Equal(["tenant-a", "tenant-b"], _store.Entries.Select(entry => entry.Scope).Order());
	}

	[Fact]
	public async Task SameKey_SameScope_Replays()
	{
		int runs = 0;
		RequestHandler<Result<string>> handler = () => ValueTask.FromResult(Result.Created($"receipt {++runs}"));
		IdempotencyBehavior<ScopedPayment, Result<string>> behavior = Behavior<ScopedPayment, Result<string>>();

		await behavior.HandleAsync(new ScopedPayment { IdempotencyKey = "s2", IdempotencyScope = "tenant-a" }, handler);
		Result<string> replay = await behavior.HandleAsync(
			new ScopedPayment { IdempotencyKey = "s2", IdempotencyScope = "tenant-a" }, handler);

		Assert.Equal(1, runs);
		Assert.Equal("receipt 1", replay.Value);
		Assert.Equal("tenant-a", Assert.Single(_store.Entries).Scope);
	}

	[Theory] // the scope follows the key's rule: an empty one or one with a space is a bug in the request
	[InlineData("")]
	[InlineData("has space")]
	[InlineData("clé")]
	public async Task InvalidScope_IsRefused_BeforeAnyTransaction(string scope)
	{
		InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
			await Behavior<ScopedPayment, Result<string>>().HandleAsync(
				new ScopedPayment { IdempotencyKey = "s3", IdempotencyScope = scope },
				Created("r")));

		Assert.Contains(typeof(ScopedPayment).ToString(), refused.Message, StringComparison.Ordinal);
		Assert.Empty(_unitOfWork.Transactions);
	}

	private IdempotencyEntry Winner(string key, Type request) => new()
	{
		Key = key,
		RequestName = request.ToString(),
		StatusCode = 200,
		ResponseJson = "\"winner\"",
		CreatedOn = _clock.GetUtcNow().UtcDateTime,
		ExpiresOn = _clock.GetUtcNow().UtcDateTime.AddHours(1),
	};
}

public sealed record ScopedPayment : IRequest<Result<string>>, IIdempotentRequest, IRequiresDataUnitOfWork
{
	public string IdempotencyKey { get; init; } = "";

	public string? IdempotencyScope { get; init; }
}

public sealed record PayInvoice(string Invoice) : IRequest<Result<string>>, IIdempotentRequest, IRequiresDataUnitOfWork
{
	public string IdempotencyKey { get; init; } = "";
}

public sealed record Nest<T> : IRequest<Result<string>>, IIdempotentRequest, IRequiresDataUnitOfWork
{
	public string IdempotencyKey { get; init; } = "";
}

public sealed record Payé : IRequest<Result<string>>, IIdempotentRequest, IRequiresDataUnitOfWork
{
	public string IdempotencyKey { get; init; } = "";
}

public sealed record ArchiveInvoice : IRequest, IIdempotentRequest, IRequiresDataUnitOfWork
{
	public string IdempotencyKey { get; init; } = "";
}

public sealed record CancelInvoice : IRequest<Result>, IIdempotentRequest, IRequiresDataUnitOfWork
{
	public string IdempotencyKey { get; init; } = "";
}

public sealed record IssueReceipt : IRequest<Receipt>, IIdempotentRequest, IRequiresDataUnitOfWork
{
	public string IdempotencyKey { get; init; } = "";
}

public class Receipt
{
	public string Number { get; init; } = "";
}

public sealed class SignedReceipt : Receipt
{
	public string Signature { get; init; } = "";
}

[JsonSerializable(typeof(Result<string>))]
[JsonSerializable(typeof(Result))]
[JsonSerializable(typeof(Receipt))]
internal sealed partial class IdempotencyTestJsonContext : JsonSerializerContext;

internal sealed class MemoryIdempotencyStore : IIdempotencyStore
{
	private readonly Dictionary<(string Key, string Name, string? Scope), IdempotencyEntry> _entries = [];

	public Exception? FailSave { get; set; }

	public bool TakeKeyOnFailure { get; set; }

	public int Finds { get; private set; }

	public IReadOnlyCollection<IdempotencyEntry> Entries => _entries.Values;

	public ValueTask<IdempotencyEntry?> FindAsync(
		string key,
		string requestName,
		string? scope,
		CancellationToken cancellationToken)
	{
		Finds++;
		return ValueTask.FromResult(_entries.GetValueOrDefault((key, requestName, scope)));
	}

	public ValueTask SaveAsync(IdempotencyEntry entry, CancellationToken cancellationToken)
	{
		if (FailSave is { } failure)
		{
			if (TakeKeyOnFailure)
			{
				_entries[(entry.Key, entry.RequestName, entry.Scope)] = entry; // the concurrent winner's row
			}

			throw failure;
		}

		_entries.Add((entry.Key, entry.RequestName, entry.Scope), entry);
		return ValueTask.CompletedTask;
	}

	public ValueTask<int> PurgeExpiredAsync(int batchSize, CancellationToken cancellationToken) =>
		ValueTask.FromResult(0);
}

/// <summary>One transaction per begin; a begin while one is active returns a participant whose commit does
/// nothing.</summary>
internal sealed class RecordingUnitOfWork : IDataUnitOfWork
{
	public List<RecordingTransaction> Transactions { get; } = [];

	public int Participants { get; private set; }

	/// <summary>Thrown by the rollback of the next transactions: the server already ended them.</summary>
	public Exception? FailRollback { get; set; }

	/// <summary>Thrown by the commit of the next transactions.</summary>
	public Exception? FailCommit { get; set; }

	public IDataConnectionScope ConnectionScope => throw new NotSupportedException();

	public IDataTransaction? CurrentTransaction => Transactions.LastOrDefault(transaction => !transaction.IsCompleted);

	public bool HasActiveTransaction => CurrentTransaction is not null;

	public Task<IDataTransaction> BeginTransactionAsync(
		IsolationLevel isolationLevel = IsolationLevel.Unspecified,
		CancellationToken cancellationToken = default)
	{
		if (HasActiveTransaction)
		{
			Participants++;
			return Task.FromResult<IDataTransaction>(
				new RecordingTransaction { Outer = (RecordingTransaction)CurrentTransaction! });
		}

		var transaction = new RecordingTransaction { FailRollback = FailRollback, FailCommit = FailCommit };
		Transactions.Add(transaction);
		return Task.FromResult<IDataTransaction>(transaction);
	}

	public IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.Unspecified) =>
		throw new NotSupportedException();

	public IDataRepository<TEntity> GetRepository<TEntity>() where TEntity : class => throw new NotSupportedException();

	public void Dispose()
	{
	}

	public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class RecordingTransaction : IDataTransaction
{
	/// <summary>The transaction this one joined: its disposal without a commit, or its rollback, makes the outer one
	/// rollback-only, as <c>DataTransactionParticipant</c> does.</summary>
	public RecordingTransaction? Outer { get; init; }

	public bool IsParticipant => Outer is not null;

	public bool IsRollbackOnly { get; private set; }

	private bool _joined;

	public Exception? FailRollback { get; init; }

	public Exception? FailCommit { get; init; }

	public bool IsCommitted { get; private set; }

	public bool IsRolledBack { get; private set; }

	public bool IsCompleted => IsCommitted || IsRolledBack;

	public DbTransaction DbTransaction => throw new NotSupportedException();

	public IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;

	public Task CommitAsync(CancellationToken cancellationToken = default)
	{
		if (FailCommit is { } failure)
		{
			return Task.FromException(failure);
		}

		Commit();
		return Task.CompletedTask;
	}

	public void Commit()
	{
		if (IsParticipant)
		{
			_joined = true;
		}
		else
		{
			IsCommitted = true;
		}
	}

	public Task RollbackAsync(CancellationToken cancellationToken = default)
	{
		if (FailRollback is { } failure)
		{
			return Task.FromException(failure);
		}

		Rollback();
		return Task.CompletedTask;
	}

	public void Rollback()
	{
		IsRolledBack = true;
		Outer?.IsRollbackOnly = true;
	}

	public void OnCommitted(Action callback)
	{
	}

	public void OnCommitted(Func<CancellationToken, ValueTask> callback)
	{
	}

	public void Dispose()
	{
		if (!IsCompleted && !_joined)
		{
			Rollback();
		}
	}

	public ValueTask DisposeAsync()
	{
		Dispose();
		return ValueTask.CompletedTask;
	}
}
