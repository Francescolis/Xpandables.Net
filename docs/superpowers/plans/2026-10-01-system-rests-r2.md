# System.Rests R2 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix every finding of the R2 correctness, performance and duplication passes on Xpandables.Rests, port the archived single paged JSON parser into System.AsyncPaged, and stop parsing response headers in System.Net.

**Architecture:** Fixes land where the root cause is: AsyncPaged (paged parser), System.Net (headers), System.Rests (client, factories, composers, definitions, attribute), System.Generators (cached attribute). Shared internals replace copied code: `RestOrdering` (stable sort), `RestComposition` (request composers), `RestResponses` (response composers). Public API breaks are documented, never kept for compatibility.

**Tech Stack:** .NET 10, C# 14, System.Text.Json source generation, Roslyn incremental generator, xUnit 2.9, Docker `mcr.microsoft.com/dotnet/sdk:10.0`.

**Spec:** `docs/superpowers/specs/2026-10-01-system-rests-r2-design.md`

## Global Constraints

- Native AOT by source generation; no reflection, no `MakeGenericType`, no `RequiresUnreferencedCode` / `RequiresDynamicCode`, no `UnconditionalSuppressMessage`; no `[Obsolete]` (replaced members are removed).
- Breaking changes are free (10.1.0 unreleased) and documented in BREAKING-CHANGES.md, MIGRATION.md, CHANGELOG.md.
- Changes outside System.Rests only in System.AsyncPaged (task 1), System.Net (task 2), System.Generators (task 13), AotProbe (task 15).
- Every fix is test first (red, then green). Tests run in the .NET SDK container (`$W/green.sh`); libraries build at 0 warnings.
- Every final-review finding is fixed, minors included. No `git push`.
- Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

- A paged body split by the transport anywhere while the pagination is requested mid-enumeration: every item and the pagination arrive (task 1 adds the split theory).
- A 200 with an empty chunked body (no Content-Length) on a result request: success without a value, not 502 (task 7 test `ResultRequest_EmptyBodyOfUnknownLength_HasNoValue`).
- Response-body logging on while the result composer reads the content as a stream: the log and the value are both complete (task 7 test `ResponseBodyLogging_LogsAndStillComposes`).
- A request header given through `IRestHeader` that is a content header on a request without a body: ignored, no exception (task 11 test `ContentHeader_WithoutBody_IsIgnored`).
- A custom `IRestAttributeBuilder` built by hand (not generated) still gets a new attribute per send when it computes one: the static cache is only in generated code (task 13 test `HandWrittenBuilder_IsCalledPerSend`).

## Rulings taken while planning (refinements of the spec, ledgered at Task 0)

- P1 — Spec §4 "a 204 on a stream request is an empty sequence": a 204 (or a body of length 0) gives a success **without a value** on every request kind; producing a typed empty sequence would need the element type at run time. Today a stream request throws `JsonException` on enumeration. Cost if wrong: stream callers must test for null.
- P2 — Spec §3 DI "defaults": `AddXRestDefaults()` registers the attribute provider and both factories with `TryAddSingleton`; composers stay explicit (`AddXRestRequestComposers()` / `AddXRestResponseComposers()`).
- P3 — Spec §5 "one location table": `HasParts` moves next to the interface checks in `RestLocationValidation`; each composer keeps its one-line `CanCompose` (a table would not shorten them). The header composer uses the bitmask test.
- P4 — Spec §5 "Uri computed once per send": the running path is read through one helper; each composer that changes the path still builds its `Uri` (one per composer that applies). Cost if wrong: one `Uri` parse per path/query composer.
- P5 — Spec §4 stream composers "share one body": they share the `RestResponses` helpers and drop `async`/`Task.Yield`; no base class (composers are public sealed).
- P6 — Spec §3 Retry-After: the delay generator is always assigned (it reads `Retry-After`, capped at `MaxDelay`); jitter applies to the computed back-off only.
- P7 — Spec §5 F6: `Accept` is added with `TryParseAdd` (validated, per send); an invalid value or content type is a `RestConfigurationException`.
- P8 — Spec §4 failure body cap: `RestResponseFailureComposer` takes `IOptions<RestClientOptions>?` (optional) and caps at `MaxLoggedBodyLength`.

---

### Task 0: Workspace and baseline

**Files:** Create `.superpowers/sdd/2026-10-01-system-rests-r2/green.sh`, `progress.md`.

- [ ] **Step 1: Workspace**

```bash
cd /c/Users/Kamersoft/Software/Xpandables.Net
W=.superpowers/sdd/2026-10-01-system-rests-r2; mkdir -p $W
sed -e "s#2026-09-30-system-data-d4-finalisation#2026-10-01-system-rests-r2#" \
    -e 's#^TESTS=.*#TESTS="${TESTS-System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj System.Net.Tests/System.Net.Tests.csproj System.Generators.Tests/System.Generators.Tests.csproj System.Rests.Tests/System.Rests.Tests.csproj}"#' \
    -e 's#^LIBS=.*#LIBS="${LIBS-System.AsyncPaged/System.AsyncPaged.csproj System.Net/System.Net.csproj System.Generators/System.Generators.csproj System.Rests/System.Rests.csproj}"#' \
    .superpowers/sdd/2026-09-30-system-data-d4-finalisation/green.sh > $W/green.sh
printf '# SDD ledger — plan: docs/superpowers/plans/2026-10-01-system-rests-r2.md\n' > $W/progress.md
grep -n "TESTS=\|LIBS=\|^W=" $W/green.sh
```

Expected: `W=.superpowers/sdd/2026-10-01-system-rests-r2`, four libraries, four test projects.

- [ ] **Step 2: Baseline** — `bash $W/green.sh` → Expected: 4 libraries `0 Warning(s)`; `Passed!` for each test project (Generators 217, Rests 306, System.Net 628, AsyncPaged: record the count). Append to the ledger: `Baseline: <counts>` and the eight planning rulings P1–P8 as `Task 0: Ruling: …` lines.

---

### Task 1: AsyncPaged — one paged JSON parser (spec §1)

**Files:**
- Modify: `System.AsyncPaged/System.Text.Json/JsonDeserializerExtensions.cs` (the PipeReader `DeserializeAsyncPagedEnumerableCore`, `TryReadPagination`, `TryReadArrayItems`)
- Test: `System.AsyncPaged.Tests/JsonPagedChunkedReadTests.cs` (append; reuses `SplitStream`, `s_typeInfo`)

**Interfaces:** Produces nothing new; public `JsonSerializer.DeserializeAsyncPagedEnumerable` overloads unchanged.

- [ ] **Step 1: Write the failing tests** — append inside `JsonPagedChunkedReadTests`:

```csharp
    private const string PaginationJson =
        """{"TotalCount":3,"PageSize":3,"CurrentPage":1,"ContinuationToken":null,"IsUnknown":false,"Skip":0,"Take":3,"HasContinuation":false,"IsFirstPage":true,"IsLastPage":true,"HasPreviousPage":false,"HasNextPage":false,"IsPaginated":true,"TotalPages":1}""";

    private const string ItemsFirstPayload =
        """{"items":[{"Id":1,"Name":"Alice"},{"Id":2,"Name":"Bob"},{"Id":3,"Name":"Carol"}],"pagination":""" + PaginationJson + "}";

    [Fact] // R2 F1 scenario A: the pagination scan used to walk over the items and drop them
    public async Task ItemsFirst_PaginationRequestedFirst_KeepsEveryItem()
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream(Encoding.UTF8.GetBytes(ItemsFirstPayload)), s_typeInfo);

        Pagination pagination = await sut.GetPaginationAsync();
        var items = new List<JsonExtensionsTests.TestItem?>();
        await foreach (JsonExtensionsTests.TestItem? item in sut)
        {
            items.Add(item);
        }

        Assert.Equal(3, pagination.TotalCount);
        Assert.Equal([1, 2, 3], items.ConvertAll(item => item!.Id));
    }

    public static TheoryData<int> EverySplitPointForItemsFirst
    {
        get
        {
            TheoryData<int> data = [];
            for (int split = 1; split < Encoding.UTF8.GetByteCount(ItemsFirstPayload); split++)
            {
                data.Add(split);
            }

            return data;
        }
    }

    [Theory] // R2 F1 scenario B: pagination requested after the first item, wherever the body is split
    [MemberData(nameof(EverySplitPointForItemsFirst))]
    public async Task PaginationRequestedMidEnumeration_KeepsEveryItem(int firstReadLength)
    {
        PipeReader reader = PipeReader.Create(new SplitStream(Encoding.UTF8.GetBytes(ItemsFirstPayload), firstReadLength));
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(reader, s_typeInfo);

        var items = new List<JsonExtensionsTests.TestItem?>();
        Pagination pagination = default;
        await using (IAsyncPagedEnumerator<JsonExtensionsTests.TestItem?> enumerator = sut.GetAsyncEnumerator())
        {
            Assert.True(await enumerator.MoveNextAsync());
            items.Add(enumerator.Current);
            pagination = await sut.GetPaginationAsync();
            while (await enumerator.MoveNextAsync())
            {
                items.Add(enumerator.Current);
            }
        }

        Assert.Equal(3, pagination.TotalCount);
        Assert.Equal([1, 2, 3], items.ConvertAll(item => item!.Id));
    }

    [Fact] // R2 owner: a root array is not a paged body unless topLevelValues is set
    public async Task RootArray_WithoutTopLevelValues_Throws()
    {
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(
            new MemoryStream("""[{"Id":1,"Name":"Alice"}]"""u8.ToArray()), s_typeInfo);

        JsonException exception = await Assert.ThrowsAsync<JsonException>(async () =>
        {
            await foreach (JsonExtensionsTests.TestItem? _ in sut)
            {
            }
        });

        Assert.Contains("\"items\"", exception.Message, StringComparison.Ordinal);
    }
```

Add `using System.IO;` if the file lacks it (it already has `System.IO.Pipelines`). If `IAsyncPagedEnumerator<T>` is not the enumerator type name, use `var enumerator = sut.GetAsyncEnumerator();` with `await using`.

- [ ] **Step 2: Run to verify they fail** — `bash $W/green.sh "FullyQualifiedName~JsonPagedChunkedReadTests"` with `TESTS=System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj LIBS=System.AsyncPaged/System.AsyncPaged.csproj`.
Expected: `ItemsFirst_PaginationRequestedFirst_KeepsEveryItem` FAILS (0 items), several `PaginationRequestedMidEnumeration_KeepsEveryItem` cases FAIL (missing items or `JsonException`), `RootArray_WithoutTopLevelValues_Throws` FAILS (no exception). The existing tests pass.

- [ ] **Step 3: Implement** — in `JsonDeserializerExtensions.cs`, replace everything from the `[Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000"…` attribute that precedes `private static IAsyncPagedEnumerable<TValue?> DeserializeAsyncPagedEnumerableCore<TValue>(PipeReader utf8Json, …` down to the end of `TryReadArrayItems` (so `TryReadPagination` goes too; `TryDeserializeValue`, `PooledList`, `OwningAsyncPagedEnumerable` and the Stream overload stay) with:

```csharp
	private static IAsyncPagedEnumerable<TValue?> DeserializeAsyncPagedEnumerableCore<TValue>(
		PipeReader utf8Json,
		JsonTypeInfo<TValue> jsonTypeInfo,
		bool topLevelValues,
		PaginationStrategy strategy,
		CancellationToken cancellationToken,
		bool ownsPipeReader = false)
	{
		ArgumentNullException.ThrowIfNull(utf8Json);
		ArgumentNullException.ThrowIfNull(jsonTypeInfo);

		PagedJsonParser<TValue> parser = new(utf8Json, jsonTypeInfo, topLevelValues, ownsPipeReader);

		return AsyncPagedEnumerable.Create(
			parser.ReadItemsAsync(cancellationToken),
			parser.ReadPaginationAsync,
			strategy);
	}

	/// <summary>
	/// The single parser behind a paged JSON sequence: the items and the pagination are read by the same code,
	/// from the same pipe position, whichever consumer asks first (archive 99f1a3e3, System.Rests R2).
	/// </summary>
	/// <remarks>
	/// <para>A <see cref="PipeReader"/> has one read position. The items iterator and the pagination request used to
	/// each drive it with their own loop, and the pagination loop reached its property by walking over everything
	/// before it: asked first on a body that places <c>pagination</c> after <c>items</c>, it consumed the items, and
	/// asked mid-array it left the iterator inside the array's closing tokens.</para>
	/// <para>Every read now goes through <see cref="PumpAsync"/>, which parses one buffer of the root object: items it
	/// meets are queued for the iterator, the root <c>pagination</c> value is kept. Only properties of the root object
	/// are recognised. Every value is taken whole or not at all: when a buffer ends inside one, the reader is rewound
	/// to the token that started it (property name included) and the next buffer parses it again.</para>
	/// <para>A root array is read as the items only with <c>topLevelValues</c>; otherwise it is not a paged body and
	/// the enumeration throws <see cref="JsonException"/>.</para>
	/// <para>All parser state is accessed under one gate; the pagination, once read, is published as an immutable
	/// reference. The items can be enumerated once: the input is a stream.</para>
	/// </remarks>
	[Diagnostics.CodeAnalysis.SuppressMessage(
		"Design",
		"CA1001:Types that own disposable fields should be disposable",
		Justification = "The parser's lifetime is the returned sequence's, which has no disposal hook reaching " +
			"here. SemaphoreSlim allocates no unmanaged resource unless AvailableWaitHandle is read, which it " +
			"is not, so collection is sufficient.")]
	private sealed class PagedJsonParser<TValue>(
		PipeReader utf8Json,
		JsonTypeInfo<TValue> jsonTypeInfo,
		bool topLevelValues,
		bool ownsPipeReader)
	{
		private readonly SemaphoreSlim _gate = new(1, 1);
		private readonly Queue<TValue?> _pending = new();
		private JsonReaderState _state = new(new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip });
		private StrongBox<Pagination>? _pagination;
		private bool _insideItemsArray;
		private bool _rootIsArray;
		private bool _completed;
		private bool _readerReleased;
		private Exception? _failure;

		public async IAsyncEnumerable<TValue?> ReadItemsAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
		{
			try
			{
				while (true)
				{
					cancellationToken.ThrowIfCancellationRequested();

					using PooledList<TValue?> batch = new(initialCapacity: 8);
					bool finished;

					await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
					try
					{
						if (_pending.Count == 0 && !_completed)
						{
							await PumpAsync(cancellationToken).ConfigureAwait(false);
						}

						while (_pending.TryDequeue(out TValue? item))
						{
							batch.Add(item);
						}

						finished = _completed;
					}
					finally
					{
						_ = _gate.Release();
					}

					for (int i = 0; i < batch.Count; i++)
					{
						yield return batch[i];
					}

					if (finished && batch.Count == 0)
					{
						break;
					}
				}

				if (_failure is not null)
				{
					ExceptionDispatchInfo.Throw(_failure);
				}
			}
			finally
			{
				await ReleaseReaderAsync().ConfigureAwait(false);
			}
		}

		public async ValueTask<Pagination> ReadPaginationAsync(CancellationToken cancellationToken)
		{
			if (Volatile.Read(ref _pagination) is { } known)
			{
				return known.Value;
			}

			await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
			try
			{
				while (true)
				{
					if (_pagination is { } found)
					{
						return found.Value;
					}

					if (_rootIsArray || _completed || _readerReleased)
					{
						return Pagination.Empty;
					}

					await PumpAsync(cancellationToken).ConfigureAwait(false);
				}
			}
			finally
			{
				_ = _gate.Release();
			}
		}

		/// <summary>Parses the next buffer of the input. Called under the gate.</summary>
		private async ValueTask PumpAsync(CancellationToken cancellationToken)
		{
			if (_readerReleased)
			{
				_completed = true;
				return;
			}

			ReadResult result = await utf8Json.ReadAsync(cancellationToken).ConfigureAwait(false);
			ReadOnlySequence<byte> buffer = result.Buffer;
			var reader = new Utf8JsonReader(buffer, result.IsCompleted, _state);
			bool needMoreData = false;

			if (_insideItemsArray)
			{
				if (TryReadArrayItems(ref reader, buffer, jsonTypeInfo, _pending))
				{
					_insideItemsArray = false;
				}
				else
				{
					needMoreData = true;
				}
			}

			while (!needMoreData && !_completed)
			{
				Utf8JsonReader tokenStart = reader;

				if (!reader.Read())
				{
					break;
				}

				if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1)
				{
					if (reader.ValueTextEquals(PaginationPropertyNameUtf8))
					{
						if (!reader.Read()
							|| !TryDeserializeValue(ref reader, buffer, PaginationJsonContext.Default.Pagination, out Pagination pagination))
						{
							reader = tokenStart;
							needMoreData = true;
							break;
						}

						Volatile.Write(ref _pagination, new StrongBox<Pagination>(pagination));
					}
					else if (reader.ValueTextEquals(ItemsPropertyNameUtf8))
					{
						if (!reader.Read())
						{
							reader = tokenStart;
							needMoreData = true;
							break;
						}

						if (reader.TokenType == JsonTokenType.StartArray)
						{
							if (!TryReadArrayItems(ref reader, buffer, jsonTypeInfo, _pending))
							{
								_insideItemsArray = true;
								needMoreData = true;
								break;
							}
						}
						else if (!reader.TrySkip())
						{
							reader = tokenStart;
							needMoreData = true;
							break;
						}
					}
					else if (!reader.TrySkip())
					{
						reader = tokenStart;
						needMoreData = true;
						break;
					}
				}
				else if (reader.TokenType == JsonTokenType.StartArray && reader.CurrentDepth == 0)
				{
					if (!topLevelValues)
					{
						_failure = new JsonException(
							"A paged JSON body must be an object with an \"items\" array (and an optional \"pagination\"); " +
							"its root is an array. Read a root array with topLevelValues: true.");
						_completed = true;
						break;
					}

					_rootIsArray = true;

					if (!TryReadArrayItems(ref reader, buffer, jsonTypeInfo, _pending))
					{
						_insideItemsArray = true;
						needMoreData = true;
						break;
					}
				}
			}

			_state = reader.CurrentState;
			utf8Json.AdvanceTo(buffer.GetPosition(reader.BytesConsumed), buffer.End);

			if (_completed)
			{
				await ReleaseReaderAsync().ConfigureAwait(false);
				return;
			}

			if (result.IsCompleted)
			{
				if (needMoreData)
				{
					_failure = new JsonException("Incomplete JSON data encountered while deserializing paged items.");
				}

				_completed = true;
				await ReleaseReaderAsync().ConfigureAwait(false);
			}
		}

		private async ValueTask ReleaseReaderAsync()
		{
			if (_readerReleased)
			{
				return;
			}

			_readerReleased = true;

			// Only a reader this call created is completed: the PipeReader overload borrows the caller's
			// (for instance HttpContext.Request.BodyReader).
			if (ownsPipeReader)
			{
				await utf8Json.CompleteAsync(_failure).ConfigureAwait(false);
			}
		}
	}

	private static bool TryReadArrayItems<TValue>(
		ref Utf8JsonReader reader,
		ReadOnlySequence<byte> buffer,
		JsonTypeInfo<TValue> jsonTypeInfo,
		Queue<TValue?> items)
	{
		while (true)
		{
			// Snapshot before each element: a buffer that ends mid-element rewinds to its first byte.
			Utf8JsonReader elementStart = reader;

			if (!reader.Read())
			{
				reader = elementStart;
				return false;
			}

			if (reader.TokenType == JsonTokenType.EndArray)
			{
				return true;
			}

			if (!TryDeserializeValue(ref reader, buffer, jsonTypeInfo, out TValue? value))
			{
				reader = elementStart;
				return false;
			}

			items.Enqueue(value);
		}
	}
```

Usings needed at the top: `System.Runtime.CompilerServices` (StrongBox, EnumeratorCancellation — already present), `System.Runtime.ExceptionServices` (present). Remove any using left unused (build warns otherwise).

- [ ] **Step 4: Run** — same command as step 2 → Expected: all `JsonPagedChunkedReadTests` pass (old split tests included). Then the full AsyncPaged suite: `TESTS=System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj LIBS=System.AsyncPaged/System.AsyncPaged.csproj bash $W/green.sh` → all pass, 0 warnings. A previous test that expected a root array without `topLevelValues` to yield nothing is a finding against the owner's ruling: update it to expect `JsonException` and ledger it.

- [ ] **Step 5: Commit**

```bash
git add System.AsyncPaged System.AsyncPaged.Tests
git commit -m "Read paged JSON with one parser (port of 99f1a3e3); a root array needs topLevelValues

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 2: System.Net — response headers without parsing (spec §2)

**Files:**
- Modify: `System.Net/Collections/HttpHeadersExtensions.cs:40-49`
- Test: `System.Net.Tests/HttpHeadersExtensionsTests.cs` (create)

- [ ] **Step 1: Failing test**

```csharp
using System.Collections;

namespace System.Net.Tests;

public sealed class HttpHeadersExtensionsTests
{
	[Fact] // System.Rests R2: headers are copied as received, without the parse the validated view runs
	public void ToElementCollection_KeepsRawValues()
	{
		using var response = new HttpResponseMessage();
		response.Headers.TryAddWithoutValidation("Cache-Control", "no-store,no-cache");
		response.Headers.TryAddWithoutValidation("X-Multi", ["a", "b"]);

		ElementCollection headers = response.Headers.ToElementCollection();

		Assert.Equal(["no-store,no-cache"], headers.GetStringValues("Cache-Control").ToArray());
		Assert.Equal(["a", "b"], headers.GetStringValues("X-Multi").ToArray());
	}
}
```

- [ ] **Step 2: RED** — `TESTS=System.Net.Tests/System.Net.Tests.csproj LIBS=System.Net/System.Net.csproj bash $W/green.sh "FullyQualifiedName~HttpHeadersExtensionsTests"` → Expected: FAIL, `Cache-Control` comes back normalised (`no-store, no-cache`) by the parse.

- [ ] **Step 3: Implement**

```csharp
        public ElementCollection ToElementCollection()
        {
            ArgumentNullException.ThrowIfNull(headers);

            // NonValidated: the values as received, through a struct enumerator. The validated view parses every
            // header of every response (and normalises its value) only to copy it.
            ElementCollection collection = [];
            foreach (KeyValuePair<string, HeaderStringValues> header in headers.NonValidated)
            {
                collection.Add(header.Key, [.. header.Value]);
            }

            return collection;
        }
```

Update the method's `<returns>` doc: "…with each header's values as received (not parsed)."

- [ ] **Step 4: GREEN** — `TESTS=System.Net.Tests/System.Net.Tests.csproj LIBS=System.Net/System.Net.csproj bash $W/green.sh` → all pass, 0 warnings. Then `bash $W/green.sh` (Rests tests compare headers): all pass.

- [ ] **Step 5: Commit** — `git add System.Net System.Net.Tests && git commit -m "Copy response headers as received, without parsing them (Rests R2)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 3: DI defaults (spec §3, backlog)

**Files:**
- Modify: `System.Rests/DependencyInjection/IRestsExtensions.cs` (provider/factory registrations and every `AddXRestClient*`)
- Test: `System.Rests.Tests/RestDefaultsRegistrationTests.cs` (create)

**Interfaces:** Produces `private static IServiceCollection AddXRestDefaults(this IServiceCollection services)`.

- [ ] **Step 1: Failing tests**

```csharp
using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>R2: the defaults never shadow a custom registration; every AddXRestClient overload registers them.</summary>
public sealed class RestDefaultsRegistrationTests
{
	[Fact]
	public void CustomRegistrations_MadeFirst_AreNotShadowedByAddXRestClient()
	{
		var services = new ServiceCollection();
		services.AddXRestRequestFactory<CustomRequestFactory>()
			.AddXRestResponseFactory<CustomResponseFactory>()
			.AddXRestAttributeProvider<CustomAttributeProvider>();
		services.AddXRestClient((_, _) => { });

		using ServiceProvider provider = services.BuildServiceProvider();

		Assert.IsType<CustomRequestFactory>(provider.GetRequiredService<IRestRequestFactory>());
		Assert.IsType<CustomResponseFactory>(provider.GetRequiredService<IRestResponseFactory>());
		Assert.IsType<CustomAttributeProvider>(provider.GetRequiredService<IRestAttributeProvider>());
	}

	[Fact]
	public void CustomRegistrations_MadeAfter_Win()
	{
		var services = new ServiceCollection();
		services.AddXRestClient((_, _) => { });
		services.AddXRestRequestFactory<CustomRequestFactory>();

		using ServiceProvider provider = services.BuildServiceProvider();

		Assert.IsType<CustomRequestFactory>(provider.GetRequiredService<IRestRequestFactory>());
	}

	[Fact]
	public void AddXRestClient_OfServiceAndClient_RegistersTheDefaults()
	{
		var services = new ServiceCollection();
		services.AddXRestClient<IRestClient, RestClient>((_, _) => { });

		using ServiceProvider provider = services.BuildServiceProvider();

		Assert.IsType<RestRequestFactory>(provider.GetService<IRestRequestFactory>());
		Assert.IsType<RestResponseFactory>(provider.GetService<IRestResponseFactory>());
		Assert.IsType<RestAttributeProvider>(provider.GetService<IRestAttributeProvider>());
	}

	[Fact]
	public void Defaults_AddedTwice_AreRegisteredOnce()
	{
		var services = new ServiceCollection();
		services.AddXRestRequestFactory().AddXRestRequestFactory();

		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IRestRequestFactory));
	}

	private sealed class CustomRequestFactory : IRestRequestFactory
	{
		public ValueTask<RestRequest> CreateRequestAsync(RestRequestContext context, CancellationToken cancellationToken = default) =>
			throw new NotSupportedException();
	}

	private sealed class CustomResponseFactory : IRestResponseFactory
	{
		public ValueTask<RestResponse> CreateResponseAsync(RestResponseContext context, CancellationToken cancellationToken = default) =>
			throw new NotSupportedException();
	}

	private sealed class CustomAttributeProvider : IRestAttributeProvider
	{
		public RestAttribute GetRestAttribute(IRestRequest request, IServiceProvider serviceProvider) =>
			throw new NotSupportedException();
	}
}
```

If an interface member signature differs (check `IRestRequestFactory.cs`, `IRestResponseFactory.cs`, `IRestAttributeProvider.cs`), match it exactly.

- [ ] **Step 2: RED** — `bash $W/green.sh "FullyQualifiedName~RestDefaultsRegistrationTests"` → Expected: `CustomRegistrations_MadeFirst…`, `AddXRestClient_OfServiceAndClient…` and `Defaults_AddedTwice…` FAIL.

- [ ] **Step 3: Implement** in `IRestsExtensions.cs`:
  - Parameterless defaults:

```csharp
	public static IServiceCollection AddXRestAttributeProvider(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<IRestAttributeProvider, RestAttributeProvider>();
		return services;
	}

	public static IServiceCollection AddXRestRequestFactory(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<IRestRequestFactory, RestRequestFactory>();
		return services;
	}

	public static IServiceCollection AddXRestResponseFactory(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<IRestResponseFactory, RestResponseFactory>();
		return services;
	}

	/// <summary>The defaults every client registration needs, added only when absent: a custom provider or factory
	/// registered before or after is never shadowed.</summary>
	private static IServiceCollection AddXRestDefaults(this IServiceCollection services) =>
		services.AddXRestAttributeProvider().AddXRestRequestFactory().AddXRestResponseFactory();
```

  - The `<TCustom>` overloads stay `AddSingleton` (last registration wins with `GetService`). Update their XML `<remarks>`: "Registers <typeparamref …/> whatever the order of the calls: the parameterless defaults only add themselves when nothing is registered."
  - Every `AddXRestClient*` overload (the four generic `AddXRestClient`, the two non-generic, the four `AddXRestClientWithResilience`) starts from `services.AddXRestDefaults()`: e.g. `services.AddXRestDefaults().AddHttpClient<IRestClient, TRestClient>(configureClient)`; the non-generic ones call the generic one, which already adds them. Remove the `.AddXRestRequestFactory().AddXRestResponseFactory()` chains.
  - Update the XML docs of the `AddXRestClient*` overloads: "Registers the attribute provider and the request and response factories when absent (see …)".

- [ ] **Step 4: GREEN** — `bash $W/green.sh` → all pass, 0 warnings.

- [ ] **Step 5: Commit** — `git add System.Rests System.Rests.Tests && git commit -m "Rest defaults registered when absent; every AddXRestClient overload adds them (R2)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 4: Interceptors, ordering, response context (spec §3, §6 ordering)

**Files:**
- Create: `System.Rests/RestOrdering.cs`
- Modify: `System.Rests/RestClient.cs` (abort branch), `System.Rests/RestRequestFactory.cs` (composer and interceptor ordering, loop break), `System.Rests/RestResponseFactory.cs` (dead abort branch, interceptor ordering, composer lookup), `System.Rests/RestResponseContext.cs` (sealed, no `IsAborted`), `System.Rests/IRestInterceptor.cs` (docs)
- Modify tests: `System.Rests.Tests/IRestResponseComposerTests.cs`, `System.Rests.Tests/RestFinalReviewTests.cs` (drop `IsAborted = …` from `RestResponseContext` initializers)
- Test: `System.Rests.Tests/RestInterceptorTests.cs` (create)

**Interfaces:** Produces `internal static class RestOrdering { internal static T[] Sort<T>(IEnumerable<T> items, Func<T, int> order); }`.

- [ ] **Step 1: Failing tests**

```csharp
using System.Net;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>R2: an interceptor abort is a client-side cancellation (499), and it stops the pipeline.</summary>
public sealed class RestInterceptorTests
{
	[Fact]
	public async Task Abort_Is499_AndLaterInterceptorsDoNotRun()
	{
		var counter = new Counter();
		int sends = 0;
		IRestClient client = RestClientBehaviourTests.Client(
			new RestClientBehaviourTests.StubHandler((_, _) =>
			{
				sends++;
				return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
			}),
			configure: services => services
				.AddSingleton(counter)
				.AddXRestRequestInterceptor<Aborting>()
				.AddXRestRequestInterceptor<Recording>());

		RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.Equal((HttpStatusCode)499, response.Result.StatusCode);
		Assert.IsType<OperationCanceledException>(response.Result.Exception);
		Assert.Equal(0, counter.Calls);
		Assert.Equal(0, sends);
	}

	[Fact]
	public void ResponseContext_IsSealed() => Assert.True(typeof(RestResponseContext).IsSealed);

	public sealed class Counter
	{
		public int Calls { get; set; }
	}

	private sealed class Aborting : IRestRequestInterceptor
	{
		public int Order => 0;

		public ValueTask InterceptAsync(RestRequestContext context, CancellationToken cancellationToken = default)
		{
			context.IsAborted = true;
			return ValueTask.CompletedTask;
		}
	}

	private sealed class Recording(Counter counter) : IRestRequestInterceptor
	{
		public int Order => 1;

		public ValueTask InterceptAsync(RestRequestContext context, CancellationToken cancellationToken = default)
		{
			counter.Calls++;
			return ValueTask.CompletedTask;
		}
	}
}
```

- [ ] **Step 2: RED** — `bash $W/green.sh "FullyQualifiedName~RestInterceptorTests"` → Expected: `Abort_Is499…` FAILS (408 and `Calls == 1`), `ResponseContext_IsSealed` FAILS.

- [ ] **Step 3: Implement**
  - `System.Rests/RestOrdering.cs` (license header as the other files):

```csharp
namespace System.Rests;

/// <summary>Orders composers and interceptors by their <c>Order</c>, keeping registration order among equals.</summary>
internal static class RestOrdering
{
	/// <summary>A stable insertion sort into a new array (never the container's): the lists are a handful of items, and
	/// LINQ's OrderBy allocated an ordered enumerable, keys and a map on every send.</summary>
	internal static T[] Sort<T>(IEnumerable<T> items, Func<T, int> order)
	{
		T[] array = [.. items];
		for (int i = 1; i < array.Length; i++)
		{
			T current = array[i];
			int key = order(current);
			int j = i - 1;
			while (j >= 0 && order(array[j]) > key)
			{
				array[j + 1] = array[j];
				j--;
			}

			array[j + 1] = current;
		}

		return array;
	}
}
```

  - `RestRequestFactory.CreateRequestAsync`: replace the LINQ composer selection by

```csharp
			IRestRequestComposer[] requestComposers = RestOrdering.Sort(
				services.GetServices<IRestRequestComposer>(), static composer => composer.Order);

			bool composed = false;
			foreach (IRestRequestComposer composer in requestComposers)
			{
				if (!composer.CanCompose(context))
				{
					continue;
				}

				composed = true;
				await composer.ComposeAsync(context, cancellationToken).ConfigureAwait(false);
			}

			if (!composed && HasParts(context.Request))
			{
				throw new RestConfigurationException(…same message…);
			}
```

  (keep the two `cancellationToken.ThrowIfCancellationRequested()` calls around the loop). `CanCompose` is evaluated just before each composer runs, after the earlier ones — record this as a Task 4 ruling: a composer whose `CanCompose` depends on an earlier composer's output now sees it.
  - `ExecuteRequestInterceptorsAsync`: `RestOrdering.Sort(services.GetServices<IRestRequestInterceptor>(), static interceptor => interceptor.Order)`; after logging the short-circuit, `break;`.
  - `RestClient.SendAsync` abort branch:

```csharp
			if (requestContext.IsAborted)
			{
				OperationCanceledException aborted = new("The request was aborted by a request interceptor.");
				LogRequestAborted(_logger, request.Name);
				return new RestResponse
				{
					Version = httpClient.DefaultRequestVersion,
					Result = Result.Failure(aborted.GetHttpStatusCode()).WithException(aborted),
				};
			}
```

  with `[LoggerMessage(EventId = 8, Level = LogLevel.Debug, Message = "Request {RequestName} was aborted by a request interceptor")] private static partial void LogRequestAborted(ILogger logger, string requestName);`. Remove `IsAborted = requestContext.IsAborted` from the `RestResponseContext` initializer.
  - `RestResponseContext`: `public sealed class`; delete `IsAborted`.
  - `RestResponseFactory`: delete the `if (context.IsAborted)` 204 branch and the short-circuit log in the interceptor loop (and `LogShortCircuitedResponse`); interceptors through `RestOrdering.Sort`; composer lookup:

```csharp
		IRestResponseComposer? composer = null;
		foreach (IRestResponseComposer candidate in services.GetServices<IRestResponseComposer>())
		{
			if (candidate.CanCompose(context))
			{
				composer = candidate;
				break;
			}
		}

		if (composer is null)
		{
			throw new RestConfigurationException($"{nameof(CreateResponseAsync)}: No composer found for the provided context.");
		}
```

  Update the class `<remarks>` (no aborted response any more; interceptors run in `Order`). If `_logger` is now unused, keep the constructor parameter (public API) and drop the field — or keep the field if another log remains.
  - `IRestInterceptor.cs` docs: request interceptor — "Runs before the composers, in ascending `Order` (registration order among equals). Setting `RestRequestContext.IsAborted` stops the pipeline: no later interceptor runs, nothing is sent, and the client returns a failed response with status 499 and an `OperationCanceledException`." Replace the wrong `<returns>` text with "A task that completes when the interception is done." Response interceptor — "Runs after the composer, in ascending `Order`; each receives the response returned by the previous one."
  - Tests: `sed -i '/IsAborted = /d'` only inside `new RestResponseContext` initializers of `IRestResponseComposerTests.cs` and `RestFinalReviewTests.cs` — check each removed line belongs to a `RestResponseContext` (request contexts keep theirs). Any test asserting the old 408 abort or the aborted 204 response is updated to the new contract and ledgered.

- [ ] **Step 4: GREEN** — `bash $W/green.sh` → all pass, 0 warnings.

- [ ] **Step 5: Commit** — `git add System.Rests System.Rests.Tests && git commit -m "Interceptor abort is a 499 that stops the pipeline; ordering without LINQ; sealed response context (R2)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 5: Resilience — Polly rejections and Retry-After (spec §3)

**Files:**
- Modify: `System.Rests/RestClient.cs` (`GetFailureStatusCode`), `System.Rests/DependencyInjection/IRestsExtensions.cs` (`ConfigureResilience`)
- Test: `System.Rests.Tests/RestResilienceTests.cs` (create)

- [ ] **Step 1: Failing tests**

```csharp
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using Polly.CircuitBreaker;
using Polly.Timeout;

namespace System.Rests.Tests;

/// <summary>R2: resilience rejections are not server answers, and the server's Retry-After is honoured.</summary>
public sealed class RestResilienceTests
{
	[Fact]
	public async Task AttemptTimeout_Is504()
	{
		IRestClient client = RestClientBehaviourTests.Client(
			new RestClientBehaviourTests.StubHandler((_, _) => throw new TimeoutRejectedException()));

		RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.Equal(HttpStatusCode.GatewayTimeout, response.Result.StatusCode);
	}

	[Fact]
	public async Task OpenCircuit_Is503()
	{
		IRestClient client = RestClientBehaviourTests.Client(
			new RestClientBehaviourTests.StubHandler((_, _) => throw new BrokenCircuitException()));

		RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.Result.StatusCode);
	}

	[Theory]
	[InlineData(0d)]
	[InlineData(0.2d)]
	public async Task RetryAfter_OverridesTheBackOff(double jitter)
	{
		int calls = 0;
		var handler = new RestClientBehaviourTests.StubHandler((_, _) =>
		{
			calls++;
			HttpResponseMessage response = calls == 1
				? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
				: new HttpResponseMessage(HttpStatusCode.OK);
			if (calls == 1)
			{
				response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
			}

			return Task.FromResult(response);
		});

		var services = new ServiceCollection();
		services.AddXRestRequestComposers().AddXRestResponseComposers();
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = RestClientTestsJsonContext.Default }));
		services.Configure<RestClientOptions>(options =>
		{
			options.Timeout = TimeSpan.FromSeconds(10);
			options.Retry = new RestRetryOptions
			{
				Delay = TimeSpan.FromSeconds(30),
				MaxDelay = TimeSpan.FromSeconds(30),
				UseExponentialBackoff = false,
				JitterFactor = jitter
			};
		});
		services.AddXRestClientWithResilience((_, http) => http.BaseAddress = new Uri("http://stub/"))
			.ConfigurePrimaryHttpMessageHandler(() => handler);
		using ServiceProvider provider = services.BuildServiceProvider();

		RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PingByIdRequest());

		Assert.Equal(HttpStatusCode.OK, response.Result.StatusCode);
		Assert.Equal(2, calls);
	}
}
```

If `RestRetryOptions` has no settable `MaxDelay`/`UseExponentialBackoff`/`JitterFactor` with these names, read `RestClientOptions.cs:140-190` and use the actual names. If the resilience timeout (`AttemptTimeout`) is shorter than the test needs, set it the same way.

- [ ] **Step 2: RED** — `bash $W/green.sh "FullyQualifiedName~RestResilienceTests"` → Expected: `AttemptTimeout_Is504` and `OpenCircuit_Is503` FAIL (500); both `RetryAfter_…` cases FAIL (408 after the 30 s delay exceeds the 10 s budget).

- [ ] **Step 3: Implement**
  - `RestClient.GetFailureStatusCode`: add before `_ =>`:

```csharp
		Polly.Timeout.TimeoutRejectedException => HttpStatusCode.GatewayTimeout,
		Polly.CircuitBreaker.BrokenCircuitException => HttpStatusCode.ServiceUnavailable,
```

  and extend its `<remarks>`: "A per-attempt timeout of the resilience pipeline → 504; an open circuit → 503: neither is an answer from the server."
  - `ConfigureResilience`, the retry options:

```csharp
					// Always assigned: it honours the server's Retry-After (capped at MaxDelay), which a null generator
					// would leave to the default only when ShouldRetryAfterHeader survived the initializer - it did not.
					// Jitter applies to the computed back-off only, never to a delay the server asked for.
					DelayGenerator = args => ValueTask.FromResult(
						RetryAfter(args.Outcome.Result, retry.MaxDelay)
						?? (retry.JitterFactor > 0
							? ApplyJitter(ComputeBaseDelay(retry, args.AttemptNumber), retry.JitterFactor, retry.MaxDelay)
							: (TimeSpan?)null)),
```

  with

```csharp
	private static TimeSpan? RetryAfter(HttpResponseMessage? response, TimeSpan maxDelay)
	{
		TimeSpan? wait = response?.Headers.RetryAfter switch
		{
			{ Delta: { } delta } => delta,
			{ Date: { } date } => date - DateTimeOffset.UtcNow,
			_ => null
		};

		return wait is { } value
			? TimeSpan.FromTicks(Math.Clamp(value.Ticks, 0, maxDelay.Ticks))
			: null;
	}
```

- [ ] **Step 4: GREEN** — `bash $W/green.sh` → all pass, 0 warnings.

- [ ] **Step 5: Commit** — `git add System.Rests System.Rests.Tests && git commit -m "Polly rejections map to 504/503; Retry-After honoured (R2)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 6: Response composition — shared helpers, no-content (spec §4)

**Files:**
- Create: `System.Rests/ResponseBuilders/RestResponses.cs`
- Modify: the six composers in `System.Rests/ResponseBuilders/`
- Test: `System.Rests.Tests/RestResponseCompositionTests.cs` (create)

**Interfaces:** Produces

```csharp
internal static class RestResponses
{
	internal static RestResponse Create(HttpResponseMessage message, Result result);
	internal static bool HasNoContent(HttpResponseMessage message);
	internal static void EnsureCanCompose(IRestResponseComposer composer, RestResponseContext context);
}
```

- [ ] **Step 1: Failing tests**

```csharp
using System.Net;

namespace System.Rests.Tests;

/// <summary>R2: a 204 or an empty body has no value, whatever the request kind and the composer order.</summary>
public sealed class RestResponseCompositionTests
{
	[Fact]
	public async Task StreamRequest_Real204_HasNoValue()
	{
		IRestClient client = RestClientBehaviourTests.Client(Respond(HttpStatusCode.NoContent));

		RestResponse response = await client.SendAsync(new RowsRequest());

		Assert.True(response.Result.IsSuccess);
		Assert.Equal(HttpStatusCode.NoContent, response.Result.StatusCode);
		Assert.Null(response.Result.GetObjectValue());
	}

	[Fact]
	public async Task PlainRequest_Real204_HasNoValue()
	{
		IRestClient client = RestClientBehaviourTests.Client(Respond(HttpStatusCode.NoContent));

		RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.Null(response.Result.GetObjectValue());
	}

	[Fact]
	public async Task PlainRequest_EmptyBodyOfUnknownLength_HasNoValue()
	{
		IRestClient client = RestClientBehaviourTests.Client(Respond(HttpStatusCode.OK));

		RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.True(response.Result.IsSuccess);
		Assert.Null(response.Result.GetObjectValue());
	}

	/// <summary>A response like SocketsHttpHandler's: no Content-Length, nothing buffered.</summary>
	internal static RestClientBehaviourTests.StubHandler Respond(HttpStatusCode status, byte[]? body = null, string? mediaType = null) =>
		new((_, _) =>
		{
			var content = new StreamContent(new UnknownLengthStream(body ?? []));
			if (mediaType is not null)
			{
				content.Headers.ContentType = new(mediaType);
			}

			return Task.FromResult(new HttpResponseMessage(status) { Content = content });
		});

	internal sealed class UnknownLengthStream(byte[] data) : MemoryStream(data)
	{
		public int Reads { get; private set; }

		public override bool CanSeek => false;

		public override int Read(byte[] buffer, int offset, int count)
		{
			Reads++;
			return base.Read(buffer, offset, count);
		}

		public override int Read(Span<byte> buffer)
		{
			Reads++;
			return base.Read(buffer);
		}

		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
		{
			Reads++;
			return base.ReadAsync(buffer, cancellationToken);
		}

		public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
		{
			Reads++;
			return base.ReadAsync(buffer, offset, count, cancellationToken);
		}
	}
}
```

- [ ] **Step 2: RED** — `bash $W/green.sh "FullyQualifiedName~RestResponseCompositionTests"` → Expected: `StreamRequest_Real204_HasNoValue` FAILS (a sequence is returned), `PlainRequest_EmptyBodyOfUnknownLength_HasNoValue` FAILS (`""`). `PlainRequest_Real204_HasNoValue` may FAIL (`""`) depending on composer order — record what it does.

- [ ] **Step 3: Implement**
  - `RestResponses.cs`:

```csharp
using System.Collections;
using System.Net;
using System.Results;

namespace System.Rests.ResponseBuilders;

/// <summary>What every response composer does the same way.</summary>
internal static class RestResponses
{
	/// <summary>The REST response of <paramref name="message"/> carrying <paramref name="result"/> and the message's headers.</summary>
	internal static RestResponse Create(HttpResponseMessage message, Result result) => new()
	{
		ReasonPhrase = message.ReasonPhrase,
		Version = message.Version,
		Result = result.WithHeaders(message.Headers.ToElementCollection())
	};

	/// <summary>Whether the response has no body to read: a 204 (which SocketsHttpHandler reports without a
	/// Content-Length), no content, or a declared or buffered length of zero.</summary>
	internal static bool HasNoContent(HttpResponseMessage message) =>
		message.StatusCode == HttpStatusCode.NoContent
		|| message.Content is null
		|| message.Content.Headers.ContentLength == 0;

	internal static void EnsureCanCompose(IRestResponseComposer composer, RestResponseContext context)
	{
		ArgumentNullException.ThrowIfNull(context);
		if (!composer.CanCompose(context))
		{
			throw new InvalidOperationException(
				$"{composer.GetType().Name} cannot compose the response: status code {context.Message.StatusCode} " +
				$"({context.Message.ReasonPhrase}).");
		}
	}
}
```

  - `RestResponseNoContentComposer.CanCompose`: `context.Message.IsSuccessStatusCode && RestResponses.HasNoContent(context.Message)`; `ComposeAsync`: `RestResponses.EnsureCanCompose(this, context); return new(RestResponses.Create(context.Message, Result.Success(context.Message.StatusCode)));` and its CA2000 justification becomes `"The response is returned to the caller, which owns and disposes it."`.
  - `RestResponseContentComposer`, `RestResponseResultComposer`, `RestResponseStreamComposer`, `RestResponseStreamPagedComposer`: add `&& !RestResponses.HasNoContent(context.Message)` to `CanCompose` (the content and result composers drop their own `Content is not null`). Their guards become `RestResponses.EnsureCanCompose(this, context);` and every `new RestResponse { … WithHeaders(…) }` becomes `RestResponses.Create(response, <result>)`. In the content composer, the general branch reads like the text branch: an empty string gives `Result.Success(response.StatusCode)`; merge the two branches into one (`string text = await ReadAsStringAsync(…); return Create(response, text.Length == 0 ? Result.Success(status) : Result.Success(text, status));`).
  - The two stream composers: drop `async` and `await Task.Yield();`, return `new ValueTask<RestResponse>(RestResponses.Create(response, Result.Success(sequence, response.StatusCode)))`; the `RestConfigurationException` when the request lacks its deserializer stays.
  - `RestResponseFailureComposer`: guard via `EnsureCanCompose`, response via `Create` (the body cap is Task 7).
  - Unused usings removed.

- [ ] **Step 4: GREEN** — `bash $W/green.sh` → all pass, 0 warnings. A test that expected `""` for an empty 200 is updated to "no value" and ledgered (P1).

- [ ] **Step 5: Commit** — `git add System.Rests System.Rests.Tests && git commit -m "Response composers share their helpers; a 204 or empty body has no value (R2)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 7: Transport, result, failure body, body logging (spec §4, §7)

**Files:**
- Modify: `System.Rests/RestClient.cs`, `System.Rests/ResponseBuilders/RestResponseResultComposer.cs`, `System.Rests/ResponseBuilders/RestResponseFailureComposer.cs`
- Test: `System.Rests.Tests/RestTransportTests.cs` (create)

- [ ] **Step 1: Failing tests**

```csharp
using System.Net;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace System.Rests.Tests;

/// <summary>R2: responses stream from the transport; results deserialize from the body; logging reads only what it logs.</summary>
public sealed class RestTransportTests
{
	[Fact]
	public async Task BinaryResponse_IsNotBufferedBeforeTheCallerReads()
	{
		byte[] bytes = [1, 2, 3, 4];
		RestResponseCompositionTests.UnknownLengthStream body = new(bytes);
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler((_, _) =>
			Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new StreamContent(body) { Headers = { ContentType = new("application/octet-stream") } }
			})));

		using RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.Equal(0, body.Reads);
		Stream stream = Assert.IsAssignableFrom<Stream>(response.Result.GetObjectValue());
		using var copy = new MemoryStream();
		await stream.CopyToAsync(copy);
		Assert.Equal(bytes, copy.ToArray());
	}

	[Fact]
	public async Task ResultRequest_UnreadableJsonOn200_Is502()
	{
		IRestClient client = RestClientBehaviourTests.Client(
			RestResponseCompositionTests.Respond(HttpStatusCode.OK, "<html>"u8.ToArray(), "text/html"));

		RestResponse response = await client.SendAsync(new GetRowRequest());

		Assert.False(response.Result.IsSuccess);
		Assert.Equal(HttpStatusCode.BadGateway, response.Result.StatusCode);
		Assert.IsAssignableFrom<JsonException>(response.Result.Exception);
	}

	[Fact] // Review Focus 2
	public async Task ResultRequest_EmptyBodyOfUnknownLength_HasNoValue()
	{
		IRestClient client = RestClientBehaviourTests.Client(RestResponseCompositionTests.Respond(HttpStatusCode.OK));

		RestResponse response = await client.SendAsync(new GetRowRequest());

		Assert.True(response.Result.IsSuccess);
		Assert.Null(response.Result.GetObjectValue());
	}

	[Fact]
	public async Task FailureBody_IsCappedInTheExceptionMessage()
	{
		IRestClient client = RestClientBehaviourTests.Client(
			RestResponseCompositionTests.Respond(HttpStatusCode.BadRequest, Encoding.UTF8.GetBytes(new string('x', 1000)), "text/plain"),
			configure: services => services.Configure<RestClientOptions>(options => options.MaxLoggedBodyLength = 10));

		RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.DoesNotContain(new string('x', 11), response.Result.Exception!.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task RequestBodyLogging_WithLoggingDisabled_DoesNotReadTheBody()
	{
		RestResponseCompositionTests.UnknownLengthStream upload = new([1, 2, 3]);
		IRestClient client = RestClientBehaviourTests.Client(
			RestResponseCompositionTests.Respond(HttpStatusCode.OK),
			configure: services => services.Configure<RestClientOptions>(options =>
			{
				options.EnableLogging = false;
				options.LogRequestBody = true;
			}));

		await client.SendAsync(new UploadRequest(upload));

		Assert.Equal(0, upload.Reads);
	}

	[Fact] // Review Focus 3
	public async Task ResponseBodyLogging_LogsAndStillComposes()
	{
		var logger = new CapturingLogger();
		IRestClient client = RestClientBehaviourTests.Client(
			RestResponseCompositionTests.Respond(HttpStatusCode.OK, """{"Id":7}"""u8.ToArray(), "application/json"),
			configure: services => services
				.AddSingleton<ILogger<RestClient>>(logger)
				.Configure<RestClientOptions>(options => options.LogResponseBody = true));

		RestResponse response = await client.SendAsync(new GetRowRequest());

		Assert.Equal(new Row(7), response.Result.GetObjectValue());
		Assert.Contains(logger.Messages, message => message.Contains("{\"Id\":7}", StringComparison.Ordinal));
	}

	private sealed class CapturingLogger : ILogger<RestClient>
	{
		public List<string> Messages { get; } = [];

		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

		public bool IsEnabled(LogLevel logLevel) => true;

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
			Messages.Add(formatter(state, exception));
	}
}

[RestGet("/row")]
public sealed partial class GetRowRequest : IRestRequestResult<Row>;

[RestPost("/upload", BodyFormat = RestSettings.BodyFormat.Stream)]
public sealed partial class UploadRequest(Stream body) : IRestStream
{
	public StreamContent GetStreamContent() => new(body);
}
```

- [ ] **Step 2: RED** — `bash $W/green.sh "FullyQualifiedName~RestTransportTests"` → Expected: `BinaryResponse_IsNotBuffered…` FAILS (`Reads > 0`), `…Is502` FAILS (200), `ResultRequest_EmptyBody…` FAILS or passes (record it), `FailureBody_IsCapped…` FAILS, `RequestBodyLogging_WithLoggingDisabled…` FAILS. `ResponseBodyLogging_LogsAndStillComposes` passes today (guard).

- [ ] **Step 3: Implement**
  - `RestClient.SendAsync`:
    - `HttpCompletionOption.ResponseHeadersRead` for every send (drop the ternary; rewrite the comment: "every response streams from the transport; composers read the body under the send's token").
    - Before logging: `bool logRequestBody = _options.LogRequestBody && _logger.IsEnabled(logLevel); bool logResponseBody = _options.LogResponseBody && !isStreaming && _logger.IsEnabled(logLevel);`
    - Request body: log only when `logRequestBody && restRequest.HttpRequestMessage.Content is { Headers.ContentLength: not null } requestContent` (a stream or chunked body is never read for a log).
    - Response body: when `logResponseBody`, **before** `CreateResponseAsync`: `await response.Content.LoadIntoBufferAsync(timeoutCts.Token)`, then read and log the excerpt; delete the post-compose block.
    - `ReadBodyForLoggingAsync` reads at most `maxLength + 1` characters and restores the position so the composer reads the whole body:

```csharp
	private static async Task<string?> ReadBodyForLoggingAsync(HttpContent content, int maxLength, CancellationToken cancellationToken)
	{
		try
		{
			Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
			if (!stream.CanSeek)
			{
				return null;
			}

			long start = stream.Position;
			char[] buffer = ArrayPool<char>.Shared.Rent(maxLength + 1);
			try
			{
				using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1024, leaveOpen: true);
				int read = await reader.ReadBlockAsync(buffer.AsMemory(0, maxLength + 1), cancellationToken).ConfigureAwait(false);
				return read <= maxLength
					? new string(buffer, 0, read)
					: string.Concat(buffer.AsSpan(0, maxLength), "…[truncated]");
			}
			finally
			{
				ArrayPool<char>.Shared.Return(buffer);
				stream.Position = start;
			}
		}
#pragma warning disable CA1031 // Diagnostics must never break the request they describe.
		catch (Exception)
#pragma warning restore CA1031
		{
			return null;
		}
	}
```

    (`using System.Buffers; using System.Text;`). Its `<remarks>`: "Reads at most `maxLength + 1` characters of a seekable (buffered) body and rewinds it."
  - `RestResponseResultComposer.ComposeAsync`:

```csharp
		RestResponses.EnsureCanCompose(this, context);
		HttpResponseMessage response = context.Message;

		// Bytes only, once: a chunked body has no length until it is buffered, and an empty one has no value.
		await response.Content.LoadIntoBufferAsync(cancellationToken).ConfigureAwait(false);
		if (response.Content.Headers.ContentLength == 0)
		{
			return RestResponses.Create(response, Result.Success(response.StatusCode));
		}

		Type type = ((IRestRequestResult)context.Request).ResultType;
		JsonTypeInfo jsonTypeInfo = RestJsonMetadata.Resolve(jsonSerializerContext, type, "result type");

		try
		{
			Stream body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
			object? value = await JsonSerializer.DeserializeAsync(body, jsonTypeInfo, cancellationToken).ConfigureAwait(false);
			return RestResponses.Create(response, Result.Success(value, response.StatusCode));
		}
		catch (JsonException exception)
		{
			// A 2xx whose body is not the declared result is not a success: the upstream answered with something the
			// caller cannot use (502), and IsSuccess must not be true with no value.
			return RestResponses.Create(response, Result.Failure(HttpStatusCode.BadGateway).WithException(exception));
		}
```

  - `RestResponseFailureComposer`: primary constructor `RestResponseFailureComposer(IOptions<RestClientOptions>? options = null)`; `private readonly int _maxBodyLength = (options?.Value ?? new RestClientOptions()).MaxLoggedBodyLength;`; the message appends `errorContent.Length <= _maxBodyLength ? errorContent : string.Concat(errorContent.AsSpan(0, _maxBodyLength), "…[truncated]")`. The result itself still parses the full body (`ToResult()`).

- [ ] **Step 4: GREEN** — `bash $W/green.sh` → all pass, 0 warnings.

- [ ] **Step 5: Commit** — `git add System.Rests System.Rests.Tests && git commit -m "Stream every response; results deserialize from the body (502 when unreadable); bounded body logging (R2)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 8: ToRestResponseValidated keeps ownership and metadata (spec §3)

**Files:** Modify `System.Rests/RestResponseExtensions.cs`. Test: append to `System.Rests.Tests/RestTransportTests.cs`.

- [ ] **Step 1: Failing test**

```csharp
	[Fact]
	public async Task ToRestResponseValidated_TakesTheResponseOver()
	{
		byte[] bytes = [5, 6];
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler((_, _) =>
		{
			var message = new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new StreamContent(new RestResponseCompositionTests.UnknownLengthStream(bytes))
				{
					Headers = { ContentType = new("application/octet-stream") }
				}
			};
			message.Headers.Add("X-Probe", "1");
			return Task.FromResult(message);
		}));

		RestResponse response = await client.SendAsync(new PingByIdRequest());
		using RestResponse<Stream> typed = response.ToRestResponseValidated<Stream>();
		response.Dispose();

		using var copy = new MemoryStream();
		await typed.Result.Value!.CopyToAsync(copy);
		Assert.Equal(bytes, copy.ToArray());
		Assert.True(typed.Result.Headers.ContainsKey("X-Probe"));
	}
```

- [ ] **Step 2: RED** — `bash $W/green.sh "FullyQualifiedName~ToRestResponseValidated_TakesTheResponseOver"` → Expected: FAIL (`ObjectDisposedException`, or headers missing).

- [ ] **Step 3: Implement**

```csharp
	public static RestResponse<TResult> ToRestResponseValidated<TResult>(
		this RestResponse response,
		bool throwOnMismatch = true)
	{
		ArgumentNullException.ThrowIfNull(response);

		if (throwOnMismatch
			&& !response.Result.TryGetValue(out TResult? _)
			&& response.Result.GetObjectValue() is { } value)
		{
			throw new InvalidOperationException(
				$"Cannot convert Result value of type '{value.GetType().Name}' to target type '{typeof(TResult).Name}'. " +
				"Use explicit cast or call with throwOnMismatch=false to get default(TResult).");
		}

		// The conversion takes the response over (its HTTP response, its timeout source) and keeps headers, location
		// and extensions: a converted binary or streaming response used to be closed by disposing the original.
		return response.ToRestResponse<TResult>();
	}
```

Update its `<remarks>`: "The converted response owns what the original owned; dispose the converted one."

- [ ] **Step 4: GREEN** — `bash $W/green.sh` → all pass.

- [ ] **Step 5: Commit** — `git add System.Rests System.Rests.Tests && git commit -m "ToRestResponseValidated takes the response over (R2)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 9: Request composers — shared helpers, JSON body as UTF-8 bytes (spec §5)

**Files:**
- Create: `System.Rests/RequestBuilders/RestComposition.cs`
- Modify: the 11 request composers, `System.Rests/RestLocationValidation.cs` (+`HasParts`), `System.Rests/RestRequestFactory.cs` (`HasParts` removed)
- Modify test: `System.Rests.Tests/IRestRequestComposerTests.cs:405`
- Test: `System.Rests.Tests/RestRequestCompositionTests.cs` (create)

**Interfaces:** Produces

```csharp
internal static class RestComposition
{
	internal static void EnsureCanCompose(IRestRequestComposer composer, RestRequestContext context);
	internal static void SetBody(RestRequestContext context, HttpContent content);
	internal static string RunningPath(RestRequestContext context);
	internal static MediaTypeHeaderValue MediaType(string value);   // Task 11 adds validation
}
internal static bool RestLocationValidation.HasParts(IRestRequest request);
```

- [ ] **Step 1: Failing test**

```csharp
using System.Net;
using System.Text.Json;

namespace System.Rests.Tests;

/// <summary>R2 request composition.</summary>
public sealed class RestRequestCompositionTests
{
	[Fact]
	public async Task JsonBody_IsSentAsUtf8Bytes_WithItsLength()
	{
		HttpRequestMessage? sent = null;
		byte[] sentBody = [];
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler(async (request, _) =>
		{
			sent = request;
			sentBody = await request.Content!.ReadAsByteArrayAsync();
			return new HttpResponseMessage(HttpStatusCode.NoContent);
		}));

		await client.SendAsync(new CreateRowRequest());

		Assert.IsType<ByteArrayContent>(sent!.Content);
		Assert.Equal("application/json; charset=utf-8", sent.Content!.Headers.ContentType!.ToString());
		Assert.Equal(sentBody.Length, sent.Content.Headers.ContentLength);
		Assert.Equal("""{"Id":3}""", System.Text.Encoding.UTF8.GetString(sentBody));
	}
}

[RestPost("/rows")]
public sealed partial class CreateRowRequest : IRestString
{
	public object GetStringContent() => new Row(3);
}
```

If `IRestString.GetStringContent()` has another signature, match `IRestRequestTypes.cs`.

- [ ] **Step 2: RED** — `bash $W/green.sh "FullyQualifiedName~RestRequestCompositionTests"` → Expected: FAIL (`StringContent`).

- [ ] **Step 3: Implement**
  - `RestComposition.cs`:

```csharp
using System.Net.Http.Headers;

namespace System.Rests.RequestBuilders;

/// <summary>What every request composer does the same way.</summary>
internal static class RestComposition
{
	internal static void EnsureCanCompose(IRestRequestComposer composer, RestRequestContext context)
	{
		ArgumentNullException.ThrowIfNull(context);
		if (!composer.CanCompose(context))
		{
			throw new InvalidOperationException("The current composer cannot compose the given request context.");
		}
	}

	/// <summary>Sets <paramref name="content"/> as the body, or adds it as a part when an earlier composer set a
	/// multipart body. Ownership passes to the message (or the multipart content), which disposes it.</summary>
	internal static void SetBody(RestRequestContext context, HttpContent content)
	{
		if (context.Message.Content is MultipartFormDataContent multipart)
		{
			multipart.Add(content);
		}
		else
		{
			context.Message.Content = content;
		}
	}

	/// <summary>The running request path: the factory seeds it from the attribute, earlier composers rewrite it.</summary>
	internal static string RunningPath(RestRequestContext context) =>
		context.Message.RequestUri?.OriginalString ?? context.Attribute.Path ?? "/";

	internal static MediaTypeHeaderValue MediaType(string value) => new(value);
}
```

  - Each composer: the `if (!CanCompose) throw` block → `RestComposition.EnsureCanCompose(this, context);` (keep `ArgumentNullException.ThrowIfNull(context)` and the cancellation check before it); the multipart-or-body block → `RestComposition.SetBody(context, content);` (string, byte array, stream, form-url-encoded, patch); path and query composers read `RestComposition.RunningPath(context)`.
  - `RestStringComposer`:

```csharp
		byte[] json = JsonSerializer.SerializeToUtf8Bytes(contentObject, ResolveBodyTypeInfo(contentObject.GetType()));
		ByteArrayContent content = new(json);
		MediaTypeHeaderValue mediaType = RestComposition.MediaType(context.Attribute.ContentType);
		mediaType.CharSet ??= "utf-8";
		content.Headers.ContentType = mediaType;
		RestComposition.SetBody(context, content);
```

    (no UTF-16 string, `Content-Length` known for retries); update the CA2000 justification to "Ownership of the content passes to the HttpRequestMessage or to the MultipartFormDataContent, which disposes it with the message." Remove the stale "<Pending>" history comment block above the serialization (keep one line: "Resolved metadata only: the reflection-based overload is not AOT-safe.").
  - `RestLocationValidation`: add

```csharp
	/// <summary>Whether the request carries a part a composer writes into the message.</summary>
	internal static bool HasParts(IRestRequest request) =>
		request is IRestPathString or IRestQueryString or IRestHeader or IRestCookie or IRestBasicAuthentication
			or IRestString or IRestByteArray or IRestFormUrlEncoded or IRestMultipart or IRestStream or IRestPatch;
```

    and `RestRequestFactory` calls it (its private `HasParts` deleted).
  - `RestHeaderComposer.CanCompose`: `(context.Attribute.Location & Location.Header) == Location.Header`.
  - `IRestRequestComposerTests.cs:405`: `Assert.IsType<ByteArrayContent>(…)` only if it composes a string body; a patch assertion changes in Task 10.

- [ ] **Step 4: GREEN** — `bash $W/green.sh` → all pass, 0 warnings. A test asserting the old `charset` spelling or `StringContent` for a JSON body is updated and ledgered.

- [ ] **Step 5: Commit** — `git add System.Rests System.Rests.Tests && git commit -m "Request composers share their helpers; JSON bodies go out as UTF-8 bytes (R2)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 10: PATCH values and content type (spec §5, F3, F11)

**Files:**
- Modify: `System.Rests/RequestBuilders/RestPatchComposer.cs`, `System.Rests/RestAttribute.cs` (`RestPatchAttribute`), `System.Rests/IPatchOperation.cs` (context entry), `System.Rests.Tests/IRestRequestComposerTests.cs:375-405` (constructor, content type), `System.Rests.Tests/RestClientBehaviourTests.cs` (`RestClientTestsJsonContext` + `string[]`), `AotProbe/Program.cs:487` (constructor)
- Test: append to `System.Rests.Tests/RestRequestCompositionTests.cs`

**Interfaces:** `public RestPatchComposer(IJsonSerializerContext jsonSerializerContext)` (breaking: was parameterless).

- [ ] **Step 1: Failing tests** — append to `RestRequestCompositionTests`, and add `[JsonSerializable(typeof(string[]))]` to `RestClientTestsJsonContext`:

```csharp
	[Fact]
	public async Task Patch_SendsValuesOfAnyType_AsJsonPatch()
	{
		HttpRequestMessage? sent = null;
		string body = string.Empty;
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler(async (request, _) =>
		{
			sent = request;
			body = await request.Content!.ReadAsStringAsync();
			return new HttpResponseMessage(HttpStatusCode.NoContent);
		}));

		RestResponse response = await client.SendAsync(new PatchPersonRequest());

		Assert.True(response.Result.IsSuccess, response.Result.Exception?.ToString());
		Assert.Equal("application/json-patch+json", sent!.Content!.Headers.ContentType!.MediaType);
		Assert.Equal(
			"""[{"op":"replace","path":"/age","value":42},{"op":"add","path":"/tags","value":["a","b"]},{"op":"remove","path":"/nick"},{"op":"move","from":"/a","path":"/b"},{"op":"test","path":"/active","value":true}]""",
			body);
	}

	[Fact]
	public async Task Patch_ValueWithoutMetadata_IsAConfigurationError() =>
		await Assert.ThrowsAsync<RestConfigurationException>(() =>
			RestClientBehaviourTests.Client(RestResponseCompositionTests.Respond(HttpStatusCode.NoContent))
				.SendAsync(new PatchUnregisteredRequest()));

	public sealed record Unregistered(int X);
```

and at namespace level:

```csharp
[RestPatch("/people/1")]
public sealed partial class PatchPersonRequest : IRestPatch
{
	public Collection<IPatchOperation> PatchOperations { get; } =
	[
		RestSettings.Patch.Replace("/age", 42),
		RestSettings.Patch.Add("/tags", new[] { "a", "b" }),
		RestSettings.Patch.Remove("/nick"),
		RestSettings.Patch.Move("/a", "/b"),
		RestSettings.Patch.Test("/active", true)
	];
}

[RestPatch("/people/2")]
public sealed partial class PatchUnregisteredRequest : IRestPatch
{
	public Collection<IPatchOperation> PatchOperations { get; } =
		[RestSettings.Patch.Replace("/thing", new RestRequestCompositionTests.Unregistered(1))];
}
```

(`using System.Collections.ObjectModel;`).

- [ ] **Step 2: RED** — `bash $W/green.sh "FullyQualifiedName~RestRequestCompositionTests"` → Expected: `Patch_SendsValuesOfAnyType…` FAILS (405 failure, `NotSupportedException`), `Patch_ValueWithoutMetadata…` FAILS (no exception: a 405 response).

- [ ] **Step 3: Implement** — `RestPatchComposer`:

```csharp
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

using static System.Rests.RestSettings;

namespace System.Rests.RequestBuilders;

/// <summary>
/// Composes the JSON Patch (RFC 6902) body of a PATCH request from <see cref="IRestPatch.PatchOperations"/>.
/// </summary>
/// <remarks>The operations are written with <see cref="Utf8JsonWriter"/>: <c>op</c>, <c>from</c> and <c>path</c> as
/// strings, <c>value</c> as JSON — primitives directly, any other type through the metadata the application registers
/// (<see cref="IJsonSerializerContext"/>), as for bodies. <see cref="IPatchOperation"/> exposes no serializable
/// members; <c>GetOperation()</c> reaches the <see cref="PatchOperation"/> that carries them.</remarks>
/// <param name="jsonSerializerContext">The metadata for operation values that are not primitives.</param>
public sealed class RestPatchComposer(IJsonSerializerContext jsonSerializerContext) : IRestRequestComposer
{
	/// <inheritdoc/>
	public int Order => 100;

	/// <inheritdoc/>
	public bool CanCompose(RestRequestContext context)
	{
		ArgumentNullException.ThrowIfNull(context);
		return context.Request is IRestPatch
			&& (context.Attribute.Location & Location.Body) == Location.Body
			&& context.Attribute.BodyFormat == BodyFormat.String;
	}

	/// <inheritdoc/>
	[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
		Justification = "Ownership of the content passes to the HttpRequestMessage or to the MultipartFormDataContent, which disposes it with the message.")]
	public ValueTask ComposeAsync(RestRequestContext context, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(context);
		cancellationToken.ThrowIfCancellationRequested();
		RestComposition.EnsureCanCompose(this, context);

		using var body = new MemoryStream();
		using (var writer = new Utf8JsonWriter(body))
		{
			writer.WriteStartArray();
			foreach (IPatchOperation item in ((IRestPatch)context.Request).PatchOperations)
			{
				PatchOperation operation = item.GetOperation();
				writer.WriteStartObject();
				writer.WriteString("op"u8, operation.Op);
				if (operation.From is not null)
				{
					writer.WriteString("from"u8, operation.From);
				}

				writer.WriteString("path"u8, operation.Path);
				if (operation.Value is { } value)
				{
					writer.WritePropertyName("value"u8);
					WriteValue(writer, value);
				}

				writer.WriteEndObject();
			}

			writer.WriteEndArray();
		}

		ByteArrayContent content = new(body.ToArray());
		content.Headers.ContentType = RestComposition.MediaType(context.Attribute.ContentType);
		RestComposition.SetBody(context, content);
		return ValueTask.CompletedTask;
	}

	private void WriteValue(Utf8JsonWriter writer, object value)
	{
		switch (value)
		{
			case string text: writer.WriteStringValue(text); break;
			case bool flag: writer.WriteBooleanValue(flag); break;
			case int number: writer.WriteNumberValue(number); break;
			case long number: writer.WriteNumberValue(number); break;
			case double number: writer.WriteNumberValue(number); break;
			case float number: writer.WriteNumberValue(number); break;
			case decimal number: writer.WriteNumberValue(number); break;
			case Guid guid: writer.WriteStringValue(guid); break;
			case DateTime date: writer.WriteStringValue(date); break;
			case DateTimeOffset date: writer.WriteStringValue(date); break;
			default:
				JsonSerializer.Serialize(writer, value,
					RestJsonMetadata.Resolve(jsonSerializerContext, value.GetType(), "patch operation value"));
				break;
		}
	}
}
```

  - `RestPatchAttribute` constructor: add `ContentType = RestSettings.ContentType.JsonPatch;` (Task 14 switches it to `MediaTypeNames.Application.JsonPatch`) and its doc: "Content type `application/json-patch+json` (RFC 6902)".
  - `IPatchOperation.cs`: delete `[JsonSerializable(typeof(Collection<IPatchOperation>))]`.
  - Tests at `IRestRequestComposerTests.cs:375-405`: `new RestPatchComposer(<the DefaultJsonSerializerContext the file already builds, or new DefaultJsonSerializerContext(new JsonSerializerOptions { TypeInfoResolver = PatchOperationJsonContext.Default })>)`; the content assertion becomes `Assert.IsType<ByteArrayContent>`.
  - `AotProbe/Program.cs:487`: `new RestPatchComposer(new ProbeSerializerContext())`, and the probe's operation value becomes `42` with the check `patchBody.Contains("\"value\":42", StringComparison.Ordinal)`.

- [ ] **Step 4: GREEN** — `bash $W/green.sh` → all pass, 0 warnings.

- [ ] **Step 5: Commit** — `git add System.Rests System.Rests.Tests AotProbe && git commit -m "PATCH writes values of any type and defaults to application/json-patch+json (R2)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 11: Content headers, media types, cookies, small per-send costs (spec §5)

**Files:**
- Modify: `RestHeaderComposer.cs` (Order, values), `RestCookieComposer.cs`, `RestPathStringComposer.cs`, `RestComposition.cs` (`MediaType`), `RestRequestFactory.cs` (`Configure`, `FinalizeHttpRequestMessage`, `ResolveHttpMethod`)
- Test: append to `System.Rests.Tests/RestRequestCompositionTests.cs`

- [ ] **Step 1: Failing tests**

```csharp
	[Fact]
	public async Task ContentHeader_GivenThroughIRestHeader_ReachesTheBody()
	{
		HttpRequestMessage? sent = null;
		IRestClient client = RestClientBehaviourTests.Client(Capture(request => sent = request));

		await client.SendAsync(new NoteRequest());

		Assert.Contains("fr", sent!.Content!.Headers.ContentLanguage);
	}

	[Fact] // Review Focus 4
	public async Task ContentHeader_WithoutBody_IsIgnored()
	{
		HttpRequestMessage? sent = null;
		IRestClient client = RestClientBehaviourTests.Client(Capture(request => sent = request));

		RestResponse response = await client.SendAsync(new HeaderOnlyRequest());

		Assert.True(response.Result.IsSuccess, response.Result.Exception?.ToString());
		Assert.Equal("1", sent!.Headers.GetValues("X-Trace").Single());
	}

	[Fact]
	public async Task Accept_WithAListAndQualities_IsSent()
	{
		HttpRequestMessage? sent = null;
		IRestClient client = RestClientBehaviourTests.Client(Capture(request => sent = request));

		RestResponse response = await client.SendAsync(new NegotiatingRequest());

		Assert.True(response.Result.IsSuccess, response.Result.Exception?.ToString());
		Assert.Equal(2, sent!.Headers.Accept.Count);
	}

	[Fact]
	public async Task ContentType_WithParameters_IsSent()
	{
		HttpRequestMessage? sent = null;
		IRestClient client = RestClientBehaviourTests.Client(Capture(request => sent = request));

		RestResponse response = await client.SendAsync(new CharsetRequest());

		Assert.True(response.Result.IsSuccess, response.Result.Exception?.ToString());
		Assert.Equal("application/json", sent!.Content!.Headers.ContentType!.MediaType);
		Assert.Equal("utf-16", sent.Content.Headers.ContentType.CharSet);
	}

	[Fact]
	public async Task MalformedAccept_IsAConfigurationError() =>
		await Assert.ThrowsAsync<RestConfigurationException>(() =>
			RestClientBehaviourTests.Client(Capture(_ => { })).SendAsync(new MalformedAcceptRequest()));

	[Fact]
	public async Task CookieValues_AreEscaped()
	{
		HttpRequestMessage? sent = null;
		IRestClient client = RestClientBehaviourTests.Client(Capture(request => sent = request));

		await client.SendAsync(new CookieRequest());

		Assert.Equal("s=a%3Bb%3Dc", sent!.Headers.GetValues("Cookie").Single());
	}

	private static RestClientBehaviourTests.StubHandler Capture(Action<HttpRequestMessage> capture) =>
		new((request, _) =>
		{
			capture(request);
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
		});
```

and at namespace level:

```csharp
[RestPost("/notes", Location = RestSettings.Location.Body | RestSettings.Location.Header)]
public sealed partial class NoteRequest : IRestString, IRestHeader
{
	public object GetStringContent() => new Row(1);
	public ElementCollection GetHeaders() => ElementCollection.With("Content-Language", "fr");
}

[RestGet("/trace", Location = RestSettings.Location.Header)]
public sealed partial class HeaderOnlyRequest : IRestHeader
{
	public ElementCollection GetHeaders() => ElementCollection.With([new ElementEntry("X-Trace", "1"), new ElementEntry("Content-Language", "fr")]);
}

[RestGet("/negotiate", Accept = "application/json, text/plain;q=0.5")]
public sealed partial class NegotiatingRequest : IRestRequest;

[RestPost("/charset", ContentType = "application/json; charset=utf-16")]
public sealed partial class CharsetRequest : IRestString
{
	public object GetStringContent() => new Row(2);
}

[RestGet("/bad", Accept = "not a media type")]
public sealed partial class MalformedAcceptRequest : IRestRequest;

[RestGet("/cookie", Location = RestSettings.Location.Cookie)]
public sealed partial class CookieRequest : IRestCookie
{
	public IDictionary<string, object?> GetCookieHeaderValue() => new Dictionary<string, object?> { ["s"] = "a;b=c" };
}
```

(`using System.Collections;` for `ElementCollection`/`ElementEntry`.) Task 12 changes `GetHeaders()`'s return type: these two methods then return `IReadOnlyCollection<ElementEntry>`.

- [ ] **Step 2: RED** — `bash $W/green.sh "FullyQualifiedName~RestRequestCompositionTests"` → Expected: `ContentHeader_GivenThroughIRestHeader…` FAILS, `Accept_WithAList…` FAILS (400), `ContentType_WithParameters…` FAILS (400), `MalformedAccept…` FAILS (a 400 response), `CookieValues_AreEscaped` FAILS. `ContentHeader_WithoutBody_IsIgnored` passes (guard).

- [ ] **Step 3: Implement**
  - `RestHeaderComposer`: `Order => 110` with doc "After the body composers (100): a content header (Content-Language, Content-Disposition…) is applied to the content, which exists by then; without a body it is ignored." Model-name path:

```csharp
            var headerValue = new StringBuilder();
            foreach (ElementEntry entry in headerSource)
            {
                if (headerValue.Length > 0)
                {
                    _ = headerValue.Append(';');
                }

                _ = headerValue.Append(entry.Key).Append(',').Append(entry.Values.ToString());
            }

            _ = context.Message.Headers.TryAddWithoutValidation(modelName, headerValue.ToString());
```

    Per-entry path (no boxing of `StringValues`):

```csharp
                _ = context.Message.Headers.Remove(parameter.Key);
                bool added = parameter.Values.Count == 1
                    ? context.Message.Headers.TryAddWithoutValidation(parameter.Key, parameter.Values.ToString())
                    : context.Message.Headers.TryAddWithoutValidation(parameter.Key, parameter.Values.ToArray());
                if (!added && context.Message.Content is { } content)
                {
                    _ = parameter.Values.Count == 1
                        ? content.Headers.TryAddWithoutValidation(parameter.Key, parameter.Values.ToString())
                        : content.Headers.TryAddWithoutValidation(parameter.Key, parameter.Values.ToArray());
                }
```

  - `RestComposition.MediaType`:

```csharp
	/// <summary>Parses a content type, parameters included (<c>application/json; charset=utf-8</c>).</summary>
	/// <exception cref="RestConfigurationException"><paramref name="value"/> is not a media type.</exception>
	internal static MediaTypeHeaderValue MediaType(string value) =>
		MediaTypeHeaderValue.TryParse(value, out MediaTypeHeaderValue? parsed)
			? parsed
			: throw new RestConfigurationException($"The content type '{value}' is not a valid media type.");
```

  - `RestRequestFactory.Configure`: `if (!message.Headers.Accept.TryParseAdd(attribute.Accept)) throw new RestConfigurationException($"The Accept value '{attribute.Accept}' is not a valid list of media types.");`. `FinalizeHttpRequestMessage`: `ContentType = RestComposition.MediaType(context.Attribute.ContentType)`; secured option without boxing per send:

```csharp
	private static readonly object s_secured = true;
	…
		((IDictionary<string, object?>)context.Message.Options)[nameof(RestAttribute.IsSecured)] = s_secured;
```

    `ResolveHttpMethod`: `RestSettings.Method.CONNECT => HttpMethod.Connect`.
  - `RestCookieComposer`: `.Append(Uri.EscapeDataString(Convert.ToString(parameter.Value, CultureInfo.InvariantCulture) ?? string.Empty))`; doc "Values are percent-encoded: a ';' or '=' in a value would otherwise start another cookie."
  - `RestPathStringComposer.AddPathString`: `path.Replace(string.Concat("{", parameter.Key, "}"), Uri.EscapeDataString(parameter.Value ?? string.Empty), StringComparison.OrdinalIgnoreCase)` (ordinal, not linguistic; delete the CA1000 suppression — the class is not generic).

- [ ] **Step 4: GREEN** — `bash $W/green.sh` → all pass, 0 warnings.

- [ ] **Step 5: Commit** — `git add System.Rests System.Rests.Tests && git commit -m "Content headers reach the body; media types with parameters; escaped cookies; fewer per-send allocations (R2)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 12: Definitions — Resolve, frozen headers, cached attribute (spec §6)

**Files:**
- Modify: `System.Rests/IRestRequestTypes.cs` (`IRestHeader.GetHeaders`), `System.Rests/RequestBuilders/RestRequestDefinitionTypes.cs`, `System.Rests/RequestBuilders/RestHeaderComposer.cs`
- Modify tests implementing `IRestHeader`: `IRestRequestComposerTests.cs:531`, `RestComposerCompositionTests.cs:185,197`, `RestRequestCompositionTests.cs` (Task 11 types), `RestClientIsolationTests.cs:65-82`, `RestRequestBuilderTests.cs:212`
- Test: `System.Rests.Tests/RestDefinitionTests.cs` (create)

**Interfaces:** `IReadOnlyCollection<ElementEntry> IRestHeader.GetHeaders()` (breaking).

- [ ] **Step 1: Failing tests**

```csharp
using System.Collections;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>R2: a definition without factories is computed once; what it hands out cannot change it.</summary>
public sealed class RestDefinitionTests
{
	[Fact]
	public void StaticDefinition_BuildsItsAttributeOnce()
	{
		IRestRequest request = RestRequestBuilder.Create().Get("/static").WithHeader("X-A", "1").Build();
		using ServiceProvider services = new ServiceCollection().BuildServiceProvider();

		RestAttribute first = ((IRestAttributeBuilder)request).Build(services);
		RestAttribute second = ((IRestAttributeBuilder)request).Build(services);

		Assert.Same(first, second);
	}

	[Fact]
	public void Headers_HandedOut_AreReadOnly()
	{
		IRestRequest request = RestRequestBuilder.Create().Get("/static").WithHeader("X-A", "1").Build();

		IReadOnlyCollection<ElementEntry> headers = ((IRestHeader)request).GetHeaders();

		Assert.False(headers is ICollection<ElementEntry> { IsReadOnly: false });
		Assert.IsNotType<ElementCollection>(headers);
	}
}
```

Use the builder's actual header method (`WithHeader`/`WithHeaders`, see `RestRequestBuilder.cs`) and `Build()` name.

- [ ] **Step 2: RED** — `bash $W/green.sh "FullyQualifiedName~RestDefinitionTests"` → Expected: compile error on `IReadOnlyCollection<ElementEntry> headers = …GetHeaders()` is not expected (ElementCollection converts); `StaticDefinition_BuildsItsAttributeOnce` FAILS (two instances), `Headers_HandedOut_AreReadOnly` FAILS (an `ElementCollection`).

- [ ] **Step 3: Implement**
  - `IRestHeader.GetHeaders()` returns `IReadOnlyCollection<ElementEntry>`; doc: "The headers to send. An implementation may return an `ElementCollection`; the composers only read."
  - `RestRequestDefinition`:

```csharp
	private readonly RestBuilderState _state;
	private readonly ResolvedValues? _resolved;
	private readonly RestAttribute? _attribute;
	private readonly IDictionary<string, string> _pathParameters;
	private readonly IDictionary<string, string?>? _queryParameters;
	private readonly IDictionary<string, object?> _cookies;

	internal RestRequestDefinition(RestBuilderState state)
	{
		_state = state.Snapshot();
		_pathParameters = _state.PathParameters is null
			? ReadOnlyDictionary<string, string>.Empty
			: new ReadOnlyDictionary<string, string>(_state.PathParameters);
		_queryParameters = _state.QueryParameters is null ? null : new ReadOnlyDictionary<string, string?>(_state.QueryParameters);
		_cookies = _state.Cookies is null
			? ReadOnlyDictionary<string, object?>.Empty
			: new ReadOnlyDictionary<string, object?>(_state.Cookies);

		// Without factories nothing depends on the send: the values and the attribute are computed once, and
		// Resolve returns this definition.
		if (_state.PathFactory is null && _state.AuthenticationFactory is null && _state.HeadersFactory is null)
		{
			_resolved = new ResolvedValues(_state.Path ?? "/", _state.AuthenticationHeader, Freeze(_state.Headers));
			_attribute = BuildAttribute(_resolved);
		}
	}

	/// <summary>The snapshot of <paramref name="source"/> for one send: it shares the source's state and read-only
	/// views and carries the values its factories computed.</summary>
	private protected RestRequestDefinition(RestRequestDefinition source, ResolvedValues resolved)
	{
		_state = source._state;
		_pathParameters = source._pathParameters;
		_queryParameters = source._queryParameters;
		_cookies = source._cookies;
		_resolved = resolved;
		_attribute = BuildAttribute(resolved);
	}

	private protected sealed record ResolvedValues(string Path, AuthenticationHeaderValue? Authentication, IReadOnlyCollection<ElementEntry>? Headers);

	internal RestRequestDefinition Resolve(IServiceProvider serviceProvider) =>
		_resolved is not null ? this : CreateResolved(ComputeValues(serviceProvider));

	private protected virtual RestRequestDefinition CreateResolved(ResolvedValues resolved) => new(this, resolved);

	private ResolvedValues ComputeValues(IServiceProvider serviceProvider) =>
		new(
			_state.Path ?? _state.PathFactory?.Invoke(serviceProvider) ?? "/",
			_state.AuthenticationHeader ?? _state.AuthenticationFactory?.Invoke(serviceProvider),
			Freeze(_state.Headers ?? _state.HeadersFactory?.Invoke(serviceProvider)));

	/// <summary>A read-only copy: nothing handed out can change the definition.</summary>
	private static ReadOnlyCollection<ElementEntry>? Freeze(ElementCollection? headers) =>
		headers is null ? null : new ReadOnlyCollection<ElementEntry>([.. headers]);

	RestAttribute IRestAttributeBuilder.Build(IServiceProvider serviceProvider) =>
		_attribute ?? BuildAttribute(ComputeValues(serviceProvider));

	private RestAttribute BuildAttribute(ResolvedValues values) => new()
	{
		Method = _state.Method!.Value,
		Path = values.Path,
		IsSecured = _state.IsSecured,
		Scheme = _state.Scheme,
		ContentType = _state.ContentType,
		Accept = _state.Accept,
		DataFormat = _state.DataFormat,   // removed in Task 14
		BodyFormat = _state.BodyFormat,   // RestSettings.BodyFormat.String in Task 14
		Location = ComputeLocation(values)
	};

	IReadOnlyCollection<ElementEntry> IRestHeader.GetHeaders() => _resolved?.Headers ?? [];
```

    (`_resolved?.Headers` is the frozen snapshot; an unresolved definition called directly hands out none, as before it handed out its static headers — keep `?? Freeze(_state.Headers) ?? []` if a test calls `GetHeaders()` on an unresolved factory definition.) Derived definitions: `private X(RestRequestDefinition source, ResolvedValues resolved) : base(source, resolved) { }` and `private protected override RestRequestDefinition CreateResolved(ResolvedValues resolved) => new X<TResult>(this, resolved);`. Delete the stale "ElementCollection is a struct" comment.
  - `RestHeaderComposer`: `IReadOnlyCollection<ElementEntry> headerSource = ((IRestHeader)context.Request).GetHeaders();`.
  - Test implementers of `IRestHeader`: return type `IReadOnlyCollection<ElementEntry>` (bodies unchanged). `RestClientIsolationTests.cs:79-82`: the handed-out headers are asserted read-only (`Assert.False(handedOut is ICollection<ElementEntry> { IsReadOnly: false })`) instead of mutated; the assertion that the definition is unchanged stays.

- [ ] **Step 4: GREEN** — `bash $W/green.sh` → all pass, 0 warnings.

- [ ] **Step 5: Commit** — `git add System.Rests System.Rests.Tests && git commit -m "Static definitions resolve to themselves; frozen headers; attribute built once (R2)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 13: Immutable RestAttribute, generated static instance (spec §6)

**Files:**
- Modify: `System.Rests/RestAttribute.cs` (setters → `init`), `System.Generators/RestRequestGenerator.cs:143-148`, any test assigning attribute properties after construction
- Test: `System.Generators.Tests/RestRequestGeneratorTests.cs` (append), `System.Rests.Tests/RestGeneratedRequestTests.cs` (append)

- [ ] **Step 1: Failing tests**
  - Generator test, beside the existing behavioural tests that emit, load into a collectible `AssemblyLoadContext` and call `Build` (reuse that helper; its name is in the file):

```csharp
	[Fact] // R2: the generated builder returns one immutable instance; init-only named arguments still bind
	public void GeneratedBuild_ReturnsOneInstance_WithItsNamedArguments()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			[RestGet("/x", IsSecured = true, Accept = "text/plain", Scheme = "Basic")]
			public sealed partial class Cached : IRestRequest;
			""", "App");

		// One load: two loads would give two distinct types (R1).
		var request = Assert.IsAssignableFrom<IRestAttributeBuilder>(Create(run, "App.Cached"));
		RestAttribute first = request.Build(Services);
		RestAttribute second = request.Build(Services);

		Assert.Same(first, second);
		Assert.True(first.IsSecured);
		Assert.Equal("text/plain", first.Accept);
		Assert.Equal("Basic", first.Scheme);
	}
```

    (`Run`, `Create` and `Services` are the file's existing helpers, `RestRequestGeneratorTests.cs:484-557`.)
  - Rests test (Review Focus 5):

```csharp
	[Fact]
	public void HandWrittenBuilder_IsCalledPerSend()
	{
		var request = new CountingBuilderRequest();
		using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
		var provider = new RestAttributeProvider();

		_ = provider.GetRestAttribute(request, services);
		_ = provider.GetRestAttribute(request, services);

		Assert.Equal(2, request.Calls);
	}

	private sealed class CountingBuilderRequest : IRestRequest, IRestAttributeBuilder
	{
		public int Calls { get; private set; }

		public RestAttribute Build(IServiceProvider serviceProvider)
		{
			Calls++;
			return new RestGetAttribute($"/n/{Calls}");
		}
	}
```

- [ ] **Step 2: RED** — `bash $W/green.sh "FullyQualifiedName~GeneratedBuild_ReturnsOneInstance|FullyQualifiedName~HandWrittenBuilder_IsCalledPerSend"` → Expected: the generator test FAILS (`Assert.Same`); the Rests test passes (guard).

- [ ] **Step 3: Implement**
  - `RestAttribute`: `Location`, `BodyFormat`, `ContentType`, `Accept`, `IsSecured`, `Scheme` (and `DataFormat` until Task 14) become `{ get; init; }`. Class doc: "Immutable: the generated builder returns one shared instance per request type."
  - `RestRequestGenerator.Source`, the `shape.Attribute` branch:

```csharp
			_ = text
				.Append(indent).Append("    ").Append(GeneratedCode).Append("\r\n")
				.Append(indent).Append("    private static readonly global::System.Rests.RestAttribute __XpandablesRestAttribute =\r\n")
				.Append(indent).Append("        ").Append(Construction(attribute)).Append(";\r\n")
				.Append("\r\n")
				.Append(indent).Append("    ").Append(GeneratedCode).Append("\r\n")
				.Append(indent).Append("    global::System.Rests.RestAttribute global::System.Rests.IRestAttributeBuilder.Build(global::System.IServiceProvider serviceProvider) =>\r\n")
				.Append(indent).Append("        __XpandablesRestAttribute;\r\n");
```

  - Generator tests that compare the emitted text verbatim (snapshot-style asserts) are updated to the new shape.
  - `grep -rn "\.\(Location\|BodyFormat\|ContentType\|Accept\|IsSecured\|Scheme\|DataFormat\) = " System.Rests System.Rests.Tests AotProbe --include=*.cs | grep -v "/obj/"`: every assignment to a `RestAttribute` after construction moves into its object initializer.

- [ ] **Step 4: GREEN** — `bash $W/green.sh` → all pass, 0 warnings.

- [ ] **Step 5: Commit** — `git add System.Rests System.Generators System.Generators.Tests System.Rests.Tests AotProbe && git commit -m "RestAttribute is immutable; the generated builder returns one static instance (R2)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 14: API cleanup and suppressions (spec §8)

**Files:**
- Modify: `System.Rests/RestSettings.cs`, `RestAttribute.cs`, `RequestBuilders/RestBuilderState.cs`, `RequestBuilders/RestRequestDefinitionTypes.cs`, `RestClientOptions.cs`, `RestClient.cs`, `RestRequestBuilder.cs`, `IRestStreamDeserializer.cs`, `IRestStreamPagedDeserializer.cs`, `IRestRequest.cs`, `IRestRequestTypes.cs`, `RequestBuilders/RestPathStringComposer.cs`, `RequestBuilders/RestQueryStringComposer.cs`
- Create: `System.Rests/RestUriExtensions.cs`; Delete: `System.Rests/GlobalSuppressions.cs`
- Modify tests: `RestAttributeTests.cs`, `RestSettingsTests.cs`, `RestClientOptionsTests.cs`, `NoReflectionTests.cs`
- Test: `System.Rests.Tests/RestApiShapeTests.cs` (create)

- [ ] **Step 1: Failing tests**

```csharp
using Microsoft.Extensions.Logging;

namespace System.Rests.Tests;

/// <summary>R2 API cleanup (tests may reflect; the library may not).</summary>
public sealed class RestApiShapeTests
{
	[Fact]
	public void DataFormat_IsGone()
	{
		Assert.Null(typeof(RestAttribute).GetProperty("DataFormat"));
		Assert.Null(typeof(RestSettings).GetNestedType("DataFormat"));
		Assert.Null(typeof(RestSettings.ContentType).GetField("DataFormats"));
	}

	[Theory]
	[InlineData("Json")]
	[InlineData("JsonPatch")]
	[InlineData("OctetStream")]
	[InlineData("TextPlain")]
	public void ContentTypeDuplicatesOfMediaTypeNames_AreGone(string name) =>
		Assert.Null(typeof(RestSettings.ContentType).GetField(name));

	[Fact]
	public void LogLevel_IsTheLoggingLogLevel() =>
		Assert.Equal(typeof(LogLevel), typeof(RestClientOptions).GetProperty(nameof(RestClientOptions.LogLevel))!.PropertyType);

	[Fact]
	public void BuilderTakesAPath() =>
		Assert.All(
			typeof(RestRequestBuilder).GetMethods().Where(method => method.Name is "Get" or "Post" or "Patch"),
			method => Assert.Contains(method.GetParameters()[1].Name, new[] { "path", "pathFactory" }));

	[Fact]
	public void StreamDeserializers_HaveNoResultType()
	{
		Assert.Null(typeof(IRestStreamDeserializer).GetProperty("ResultType"));
		Assert.Null(typeof(IRestStreamPagedDeserializer).GetProperty("ResultType"));
	}

	[Fact]
	public void UriHelpers_LiveInRestUriExtensions()
	{
		Assert.NotNull(typeof(RestClient).Assembly.GetType("System.Rests.RestUriExtensions"));
		Assert.Null(typeof(RestClient).Assembly.GetType("System.Rests.RequestBuilders.HttpClientRequestQueryStringExtensions"));
		Assert.Null(typeof(RequestBuilders.RestPathStringComposer).GetMethod("AddPathString"));
	}
}
```

  and in `NoReflectionTests.LibrarySources_DoNotContain` add `[InlineData("Justification = \"<Pending>\"")]`.

- [ ] **Step 2: RED** — `bash $W/green.sh "FullyQualifiedName~RestApiShapeTests|FullyQualifiedName~NoReflectionTests"` → Expected: every `RestApiShapeTests` case FAILS; the `<Pending>` case FAILS listing the files.

- [ ] **Step 3: Implement**
  - `RestSettings`: delete `enum DataFormat`, `ContentType.DataFormats` and the 20 constants `Json, JsonPatch, JsonProblem, Xml, Jpeg, Png, Gif, Svg, Webp, Pdf, Zip, TextPlain, TextHtml, TextXml, TextCss, TextJavascript, MultipartByteRanges, MultipartFormData, FormUrlEncoded, OctetStream`; keep `Apng`, `JsonHeader` (`[MediaTypeNames.Application.Json, "text/json", "text/x-json", MediaTypeNames.Text.JavaScript, "*+json"]`), `XmlHeader` (`[MediaTypeNames.Application.Xml, MediaTypeNames.Text.Xml, "*+xml", "*"]`). Class doc: "Media types not in `System.Net.Mime.MediaTypeNames`." Remove the three CA1034 suppressions. CA1720 on `BodyFormat.String`: justification "String names the body format (a string body); the member is public API."
  - Every library use of a removed constant → `System.Net.Mime.MediaTypeNames` (`RestAttribute` defaults, `RestPatchAttribute` → `MediaTypeNames.Application.JsonPatch`, `RestBuilderState`); `grep -rn "RestSettings.ContentType\.\|ContentType\.\(Json\|Xml\|JsonPatch\|OctetStream\|TextPlain\|MultipartFormData\|FormUrlEncoded\)" System.Rests --include=*.cs` comes back with `Apng`/`JsonHeader`/`XmlHeader` only.
  - `RestAttribute`: delete `DataFormat`; CA1813 justification "The base of RestGet/RestPost/… and of the attributes IRestAttributeBuilder implementations return; it cannot be sealed."
  - `RestBuilderState`: delete `DataFormat` and `BodyFormat` (and from `Snapshot()`); `RestRequestDefinition.BuildAttribute`: `BodyFormat = BodyFormat.String`, no `DataFormat`.
  - `RestClientOptions.LogLevel`: `public LogLevel LogLevel { get; set; } = LogLevel.Information;` (`using Microsoft.Extensions.Logging;`), doc cref `LogLevel.Information`; delete `enum RestLogLevel`; `RestClient`: `LogLevel logLevel = _options.LogLevel;`, delete `ToLogLevel`.
  - `RestRequestBuilder`: in every verb method `string url` → `string path`, `Func<IServiceProvider, string> urlFactory` → `pathFactory`, bodies `= url` → `= path`, `= urlFactory` → `= pathFactory`, docs `<param name="url">The request URL.</param>` → `<param name="path">The request path, relative to the client's base address; it may hold {placeholders}.</param>` and the factory alike. Delete `GlobalSuppressions.cs`; the build must stay at 0 warnings (CA1054 does not fire on `path`).
  - `IRestStreamDeserializer` / `IRestStreamPagedDeserializer`: delete `ResultType` (non-generic declaration, generic `new` member and explicit implementation).
  - `RestUriExtensions.cs`:

```csharp
using System.Text;
using System.Text.Encodings.Web;

namespace System.Rests;

/// <summary>Builds request paths: placeholder substitution and query strings.</summary>
public static class RestUriExtensions
{
	/// <summary>Replaces each <c>{key}</c> placeholder of <paramref name="path"/> (ordinal, case-insensitive) with its
	/// percent-encoded value.</summary>
	/// <remarks>Values are percent-encoded: substituting them raw let a value containing '/', '?', '#' or ".." rewrite
	/// the route rather than fill a segment of it.</remarks>
	public static string AddPathString(this string path, IDictionary<string, string> pathString)
	{
		ArgumentNullException.ThrowIfNull(path);
		ArgumentNullException.ThrowIfNull(pathString);

		foreach (KeyValuePair<string, string> parameter in pathString)
		{
			path = path.Replace(
				string.Concat("{", parameter.Key, "}"),
				Uri.EscapeDataString(parameter.Value ?? string.Empty),
				StringComparison.OrdinalIgnoreCase);
		}

		return path;
	}

	/// <summary>Appends <paramref name="queryString"/> to <paramref name="path"/>, before any fragment; null values are
	/// omitted (a bare "key=" would be a different thing on the wire: present but empty).</summary>
	public static string AddQueryString(this string path, IDictionary<string, string?>? queryString)
	{
		ArgumentNullException.ThrowIfNull(path);
		if (queryString is null)
		{
			return path;
		}

		int anchorIndex = path.IndexOf('#', StringComparison.Ordinal);
		string beforeAnchor = anchorIndex == -1 ? path : path[..anchorIndex];
		string anchor = anchorIndex == -1 ? string.Empty : path[anchorIndex..];
		bool hasQuery = beforeAnchor.Contains('?', StringComparison.Ordinal);

		StringBuilder builder = new(path.Length + (16 * queryString.Count));
		_ = builder.Append(beforeAnchor);
		foreach (KeyValuePair<string, string?> parameter in queryString)
		{
			if (parameter.Value is null)
			{
				continue;
			}

			_ = builder.Append(hasQuery ? '&' : '?')
				.Append(UrlEncoder.Default.Encode(parameter.Key))
				.Append('=')
				.Append(UrlEncoder.Default.Encode(parameter.Value));
			hasQuery = true;
		}

		return builder.Append(anchor).ToString();
	}
}
```

    Delete `RestPathStringComposer.AddPathString` and `HttpClientRequestQueryStringExtensions`; the composers call `basePath.AddPathString(…)` / `basePath.AddQueryString(…)`.
  - Suppressions: `IRestRequest.cs` — remove the CA1711 on `IRestRequestResult` and on `IRestRequestStreamPaged`; justify the ones on `IRestRequestStream` and `IRestRequestStream<T>`: "A request whose response is streamed; the name describes the request, not a Stream subtype." `IRestRequestTypes.cs` — CA1711 on `IRestStream`: "A request whose body is a stream; the name describes the request, not a Stream subtype." If removing a suppression makes the build warn, the rule does fire: put it back with a justification and ledger it.
  - `RestSettings.Operation` constants: each doc becomes one line, e.g. `/// <summary>The <c>add</c> operation (RFC 6902 §4.1); see <see cref="Patch.Add(string, object)"/>.</summary>` — the long descriptions stay on `Patch`.
  - Tests: `RestAttributeTests`, `RestSettingsTests`, `RestClientOptionsTests` drop the cases for removed members and use `MediaTypeNames` / `LogLevel`.

- [ ] **Step 4: GREEN** — `bash $W/green.sh` → all pass, 0 warnings; `grep -rn "<Pending>" System.Rests --include=*.cs` → only comment lines, if any.

- [ ] **Step 5: Commit** — `git add -A System.Rests System.Rests.Tests && git commit -m "Rests API cleanup: DataFormat, duplicated media types, RestLogLevel, url parameters and ResultType removed; every suppression justified (R2)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 15: Docs, AOT probe, closing (spec §9)

**Files:**
- Modify: `System.Rests/README.md`, `BREAKING-CHANGES.md`, `MIGRATION.md`, `CHANGELOG.md`, `AotProbe/Program.cs`, `docs/superpowers/backlog/2026-09-30-system-rests-r2.md`, memory `library-review-program.md`
- Create: `$W/flow.sh`, `$W/flow-probe/{Probe.csproj,NuGet.config,Program.cs}`

- [ ] **Step 1: README** — `System.Rests/README.md`: replace `response.IsSuccess/IsFailure/StatusCode/Headers` with `response.Result.IsSuccess`, `response.Result.StatusCode`, `response.Result.Headers`; the PATCH sample uses `RestContentPatch<T>` with `PatchOperationsBuilder = …` (or a class with a `Collection<IPatchOperation>` property) and says values of any type are written, content type `application/json-patch+json`; stream samples read `response.Result.GetObjectValue()` as `IAsyncEnumerable<T>` / `IAsyncPagedEnumerable<T>` (no `StreamAsync()`); "request/response builders" → "factories"; fix or remove the `#-xpandablesnet` back-to-top link; document: 204/empty → no value; 499 abort; 502 unreadable result; Retry-After; `MediaTypeNames`; `LogLevel`; `GetHeaders()` read-only; `RestAttribute` immutable.
- [ ] **Step 2: Release docs** — BREAKING-CHANGES and MIGRATION, one entry each with before/after: `DataFormat` removed; `RestSettings.ContentType` constants → `MediaTypeNames`; `RestLogLevel` → `LogLevel`; builder `url`/`urlFactory` → `path`/`pathFactory`; `RestAttribute` init-only; `IRestHeader.GetHeaders()` → `IReadOnlyCollection<ElementEntry>`; `RestResponseContext` sealed, `IsAborted` removed; `ResultType` removed from the deserializers; `RestPatchComposer(IJsonSerializerContext)`; `RestUriExtensions`; interceptor abort 499 (was 408); 2xx unreadable result 502 (was 2xx); Polly rejections 504/503 (was 500); empty 200 no value (was `""`); paged root array without `topLevelValues` throws; `ToElementCollection` raw values. CHANGELOG 10.1.0: the fixes and performance items in one line each.
- [ ] **Step 3: AotProbe** — `AotProbe/Program.cs`: add

```csharp
[RestGet("/paged")]
internal sealed partial class ProbePagedItemsRequest : IRestRequestStreamPaged<ProbeItem>;
```

  `ProbeRestHandler` answers `/paged` with `{"items":[{"Id":1,"Name":"first"},{"Id":2,"Name":"second"}],"pagination":{"TotalCount":2,"PageSize":2,"CurrentPage":1,"ContinuationToken":null,"IsUnknown":false,"Skip":0,"Take":2,"HasContinuation":false,"IsFirstPage":true,"IsLastPage":true,"HasPreviousPage":false,"HasNextPage":false,"IsPaginated":true,"TotalPages":1}}`; `ExerciseRestsAsync` sends it, calls `GetPaginationAsync()` **before** enumerating, and requires `TotalCount == 2` and two items.
- [ ] **Step 4: flow probe** — `$W/flow-probe/Probe.csproj` and `NuGet.config` copied from `.superpowers/sdd/2026-09-30-system-data-d4-finalisation/flow-probe/`, with the package references `Xpandables.Rests 10.1.0` and `Microsoft.Extensions.DependencyInjection 10.0.11` (and `Microsoft.Extensions.Http 10.0.11`) instead of Data/Sqlite. `Program.cs`:

```csharp
using System.Collections.ObjectModel;
using System.Net;
using System.Rests;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
	new JsonSerializerOptions { TypeInfoResolver = ProbeJsonContext.Default }));
services.AddXRestRequestComposers().AddXRestResponseComposers();
services.AddXRestClient((_, http) => http.BaseAddress = new Uri("http://probe/"))
	.ConfigurePrimaryHttpMessageHandler(() => new ProbeHandler());
await using ServiceProvider provider = services.BuildServiceProvider();
IRestClient client = provider.GetRequiredService<IRestClient>();

using RestResponse item = await client.SendAsync(new GetItem());
using RestResponse patched = await client.SendAsync(new PatchItem());
using RestResponse paged = await client.SendAsync(new PagedItems());
var items = (IAsyncPagedEnumerable<Item?>)paged.Result.GetObjectValue()!;
Pagination pagination = await items.GetPaginationAsync();
int count = 0;
await foreach (Item? _ in items)
{
	count++;
}

bool ok = item.Result.GetObjectValue() is Item { Id: 1 } && patched.Result.IsSuccess && pagination.TotalCount == 2 && count == 2;
Console.WriteLine($"item={item.Result.StatusCode} patch={patched.Result.StatusCode} paged={count}/{pagination.TotalCount}");
return ok ? 0 : 1;

[RestGet("/item")]
public sealed partial class GetItem : IRestRequestResult<Item>;

[RestPatch("/item")]
public sealed partial class PatchItem : IRestPatch
{
	public Collection<IPatchOperation> PatchOperations { get; } = [RestSettings.Patch.Replace("/count", 42)];
}

[RestGet("/items")]
public sealed partial class PagedItems : IRestRequestStreamPaged<Item>;

public sealed record Item(int Id);

[JsonSerializable(typeof(Item))]
internal sealed partial class ProbeJsonContext : JsonSerializerContext;

internal sealed class ProbeHandler : HttpMessageHandler
{
	private const string Paged =
		"""{"items":[{"Id":1},{"Id":2}],"pagination":{"TotalCount":2,"PageSize":2,"CurrentPage":1,"ContinuationToken":null,"IsUnknown":false,"Skip":0,"Take":2,"HasContinuation":false,"IsFirstPage":true,"IsLastPage":true,"HasPreviousPage":false,"HasNextPage":false,"IsPaginated":true,"TotalPages":1}}""";

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		if (request.Method == HttpMethod.Patch)
		{
			string body = await request.Content!.ReadAsStringAsync(cancellationToken);
			return new HttpResponseMessage(body.Contains("\"value\":42", StringComparison.Ordinal) ? HttpStatusCode.NoContent : HttpStatusCode.BadRequest);
		}

		string json = request.RequestUri!.AbsolutePath.EndsWith("/items", StringComparison.Ordinal) ? Paged : """{"Id":1}""";
		return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
	}
}
```

  `$W/flow.sh`: the D4 `flow.sh` with `W` set to this workspace, packing `System.AsyncPaged System.Generators System.Net System.Rests`, checking `grep -i 'Xpandables.Generators' /src/System.Rests/obj/Release/Xpandables.Rests.10.1.0.nuspec`, then publishing and running the probe as D4 does.
- [ ] **Step 5: Run** — `bash $W/flow.sh` → Expected: `publish rc=0`, no `IL2xxx/IL3xxx` lines, the probe prints `item=OK patch=NoContent paged=2/2`, `run rc=0`. A warning from Xpandables.Rests or Xpandables.AsyncPaged is a finding: fix it test-first in the owning code and ledger it.
- [ ] **Step 6: Close** — the backlog file gets a closing line ("Closed by R2, spec docs/superpowers/specs/2026-10-01-system-rests-r2-design.md"); memory `library-review-program.md` gets the R2 status line; `bash $W/green.sh` green.
- [ ] **Step 7: Commit** — `git add System.Rests AotProbe BREAKING-CHANGES.md MIGRATION.md CHANGELOG.md docs && git commit -m "Document System.Rests R2; the AOT probe reads a paged stream and sends a typed PATCH" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

## After the tasks

Final whole-branch review (Opus, read-only: no git stash/checkout/switch/reset/clean/restore/commit/add), with this plan's Review Focus and the ledger's `Ruling:` lines; every finding fixed test-first, minors included; then the finishing menu — the owner chooses the merge.
