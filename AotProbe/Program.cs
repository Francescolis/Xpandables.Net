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
using System.ComponentModel.DataAnnotations.Schema;
using System.Data;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Security.Claims;
using System.Events;
using System.Handlers;
using System.Handlers.Generated;
using System.IO.Pipelines;
using System.Net;
using System.Optionals;
using System.Results;
using System.Rests;
using System.Rests.RequestBuilders;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;

namespace AotProbe;

/// <summary>
/// Exercises the public entry points of the nine AOT-compatible shipped libraries so that a
/// whole-program AOT publish has something to analyse.
/// </summary>
/// <remarks>
/// This is a compile-and-run gate, not a test. Its value is in the warnings the publish emits and in
/// the published binary completing without a <see cref="PlatformNotSupportedException"/> or a missing
/// -metadata failure — the two ways an AOT break actually surfaces at run time.
/// </remarks>
internal static class Program
{
	private static async Task<int> Main()
	{
		try
		{
			await StageAsync("mediator", ExerciseMediatorAsync).ConfigureAwait(false);
			await StageAsync("events", ExerciseEventsAsync).ConfigureAwait(false);
			await StageAsync("async-paged", ExerciseAsyncPagedAsync).ConfigureAwait(false);
			await StageAsync("paged-json", ExercisePagedJsonRoundTripAsync).ConfigureAwait(false);
			await StageAsync("cursor", ExerciseCursorAsync).ConfigureAwait(false);
			await StageAsync("data", () => { ExerciseData(); return Task.CompletedTask; }).ConfigureAwait(false);
			await StageAsync("rests", ExerciseRestsAsync).ConfigureAwait(false);
			await StageAsync("optional-json", () => { ExerciseOptionalJson(); return Task.CompletedTask; }).ConfigureAwait(false);
			await StageAsync("validations", () => { ExerciseValidations(); return Task.CompletedTask; }).ConfigureAwait(false);
			await StageAsync("data-predicates", () => { ExerciseDataPredicates(); return Task.CompletedTask; }).ConfigureAwait(false);
			await StageAsync("data-compiled", () => { ExerciseCompiledQueries(); return Task.CompletedTask; }).ConfigureAwait(false);
			await StageAsync("aspnetcore", ExerciseAspNetCoreAsync).ConfigureAwait(false);
			await StageAsync("handler-behaviors", ExerciseHandlerBehaviorsAsync).ConfigureAwait(false);
			await StageAsync("idempotency-sqlite", ExerciseIdempotencySqliteAsync).ConfigureAwait(false);
			await StageAsync("data-sqlite", ExerciseDataSqliteAsync).ConfigureAwait(false);
			await StageAsync("events-sqlite", ExerciseEventStoreSqliteAsync).ConfigureAwait(false);
			await StageAsync("events-relay-sqlite", ExerciseRelaySqliteAsync).ConfigureAwait(false);
			await StageAsync("sagas-sqlite", SagaProbe.ExerciseAsync).ConfigureAwait(false);
			await StageAsync("sagas-operations", SagaProbe.ExerciseOperationsEndpointsAsync).ConfigureAwait(false);

			Console.WriteLine("AOT probe: all exercises completed.");
			return 0;
		}
		catch (Exception exception)
		{
			Console.Error.WriteLine($"AOT probe FAILED: {exception}");
			return 1;
		}
	}

	/// <summary>
	/// Runs one exercise under a hard timeout so that a deadlock is reported as a named failure rather
	/// than an indefinite hang with no output.
	/// </summary>
	private static async Task StageAsync(string name, Func<Task> exercise)
	{
		Console.WriteLine($"[{name}] start");

		Task work = exercise();
		Task completed = await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(30))).ConfigureAwait(false);

		if (completed != work)
		{
			throw new TimeoutException($"Exercise '{name}' did not complete within 30 seconds.");
		}

		await work.ConfigureAwait(false);

		Console.WriteLine($"[{name}] ok");
	}

	private static async Task ExerciseMediatorAsync()
	{
		ServiceCollection services = new();
		services.AddXMediator();

		// The explicit generic registration is the AOT-safe path, and the one the source generator
		// emits. The assembly-scanning overloads are deliberately not called here: they are annotated
		// RequiresUnreferencedCode/RequiresDynamicCode, so calling them would produce the very warnings
		// this probe exists to detect, and drown out the ones that matter.
		services.AddXRequestHandler<ProbeRequest, string, ProbeHandler>();
		services.AddXStreamRequestHandler<ProbeStreamRequest, int, ProbeStreamHandler>();
		services.AddXStreamPagedRequestHandler<ProbePagedRequest, int, ProbePagedHandler>();

		using ServiceProvider provider = services.BuildServiceProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		int handlerSpans = 0;
		using ActivityListener handlerListener = new()
		{
			ShouldListenTo = static source => source.Name == "Xpandables.Handlers",
			Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
			ActivityStopped = activity =>
			{
				if (activity.OperationName == "handle ProbeRequest")
				{
					Interlocked.Increment(ref handlerSpans);
				}
			},
		};
		ActivitySource.AddActivityListener(handlerListener);

		string response = await mediator.SendAsync<ProbeRequest, string>(new ProbeRequest()).ConfigureAwait(false);
		Require(response == "probe", "mediator typed dispatch");
		Require(handlerSpans == 1, $"Xpandables.Handlers span ({handlerSpans})");

		int streamed = 0;
		await foreach (int _ in mediator.CreateStreamAsync<ProbeStreamRequest, int>(new ProbeStreamRequest())
			.ConfigureAwait(false))
		{
			streamed++;
		}

		Require(streamed == 3, "mediator stream dispatch");

		await using IAsyncPagedEnumerable<int> paged = mediator.CreateStreamPagedAsync<ProbePagedRequest, int>(new ProbePagedRequest());
		Pagination pagination = await paged.GetPaginationAsync().ConfigureAwait(false);
		Require(pagination.TotalCount == 3, "mediator paged pagination");

		// The non-generic overloads go through IRequestProvider, which resolves a delegate from a
		// registered resolver — the path the scanning registration builds reflectively.
		string viaResolver = await mediator.SendAsync<string>(new ProbeRequest()).ConfigureAwait(false);
		Require(viaResolver == "probe", "mediator resolver dispatch");
	}

	private static async Task ExerciseEventsAsync()
	{
		ServiceCollection services = new();
		services.AddXEventPublisher();

		using ServiceProvider provider = services.BuildServiceProvider();

		IEventPublisher publisher = provider.GetRequiredService<IEventPublisher>();
		IEventSubscriber subscriber = provider.GetRequiredService<IEventSubscriber>();

		int observed = 0;
		subscriber.Subscribe<ProbeEvent>(_ => observed++);

		await publisher.PublishAsync(new ProbeEvent()).ConfigureAwait(false);

		Require(observed == 1, "event publish/subscribe");
	}

	private static async Task ExerciseAsyncPagedAsync()
	{
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(
			Source(),
			_ => ValueTask.FromResult(Pagination.FromTotalCount(3)));

		int sum = 0;
		await foreach (int item in paged.WithCancellation(CancellationToken.None).ConfigureAwait(false))
		{
			sum += item;
		}

		Require(sum == 6, "async paged enumeration");

		// The paged LINQ operators shadow the BCL names, so exercising a chain here proves the
		// generic instantiations survive trimming and that the result stays paged (not degraded
		// to IAsyncEnumerable, which would not compile against IAsyncPagedEnumerable below).
		IAsyncPagedEnumerable<string> projected = paged
			.Where(static value => value > 1)
			.OrderByDescending(static value => value)
			.ThenBy(static value => value)
			.Select(static value => $"n{value}");

		var ordered = new List<string>();
		await foreach (string item in projected.WithCancellation(CancellationToken.None).ConfigureAwait(false))
		{
			ordered.Add(item);
		}

		Require(ordered.Count == 2 && ordered[0] == "n3" && ordered[1] == "n2", "paged linq chain");

		Pagination projectedPagination = await projected.GetPaginationAsync().ConfigureAwait(false);
		Require(projectedPagination.TotalCount is null && projectedPagination.ContinuationToken is null, "paged linq pagination flow (a filter drops the total)");

		await paged.DisposeAsync().ConfigureAwait(false);

		static async IAsyncEnumerable<int> Source()
		{
			for (int i = 1; i <= 3; i++)
			{
				await Task.Yield();
				yield return i;
			}
		}
	}

	private static async Task ExercisePagedJsonRoundTripAsync()
	{
		Pipe pipe = new();

		IAsyncPagedEnumerable<ProbeItem> items = AsyncPagedEnumerable.Create(
			Source(),
			_ => ValueTask.FromResult(Pagination.FromTotalCount(2)));

		await JsonSerializerExtensions.SerializeAsyncPaged(
			pipe.Writer,
			items,
			ProbeJsonContext.Default.ProbeItem).ConfigureAwait(false);

		// The writer is caller-owned, so the serializer deliberately does not complete it — completing a
		// pipe the caller still owns is exactly the bug that was fixed in JsonSerializerExtensions.
		// Sequential serialise-then-read on a single pipe therefore has to signal end-of-data here, or
		// the reader waits forever for a continuation that is never written.
		await pipe.Writer.CompleteAsync().ConfigureAwait(false);

		List<ProbeItem?> read = [];

		IAsyncPagedEnumerable<ProbeItem?> deserialized = JsonDeserializerExtensions.DeserializeAsyncPagedEnumerable(
			pipe.Reader,
			ProbeJsonContext.Default.ProbeItem);

		await foreach (ProbeItem? item in deserialized.WithCancellation(CancellationToken.None).ConfigureAwait(false))
		{
			read.Add(item);
		}

		Require(read.Count == 2, "paged JSON round trip");
		Require(read[0]?.Name == "first", "paged JSON payload");

		await deserialized.DisposeAsync().ConfigureAwait(false);

		// The header is bounded; the items are read once.
		IAsyncPagedEnumerable<ProbeItem?> capped = JsonDeserializerExtensions.DeserializeAsyncPagedEnumerable(
			new MemoryStream("{\"meta\":\"0123456789012345678901234567890123456789\",\"items\":[]}"u8.ToArray()),
			ProbeJsonContext.Default.ProbeItem,
			readerOptions: new PagedJsonReaderOptions { MaxHeaderBytes = 16 });
		bool refused = false;
		try
		{
			_ = await capped.GetPaginationAsync().ConfigureAwait(false);
		}
		catch (JsonException)
		{
			refused = true;
		}

		Require(refused, "paged JSON header limit");
		await capped.DisposeAsync().ConfigureAwait(false);

		static async IAsyncEnumerable<ProbeItem> Source()
		{
			await Task.Yield();
			yield return new ProbeItem { Id = 1, Name = "first" };
			yield return new ProbeItem { Id = 2, Name = "second" };
		}
	}

	private static async Task ExerciseCursorAsync()
	{
		// A cursor reads a row's key with the delegate it carries (never compiling an expression), formats it invariantly
		// through the CursorTokenConverter<T> chosen for the key type (no reflection), and checks the key of a token it reads.
		ProbeItem row = new() { Id = 42, Name = "abc" };

		CursorOptions<ProbeItem> byId = CursorOptions.For<ProbeItem>().WithKey(item => item.Id, item => item.Id).Unique().Build();
		Require(byId.ParseToken(byId.FormatToken(row))?.Key == "42", "int cursor round trip");

		CursorOptions<ProbeItem> byNameThenId = CursorOptions.For<ProbeItem>()
			.WithKey(item => item.Name!, item => item.Name!)
			.ThenBy(item => item.Id, item => item.Id)
			.Build();
		Require(byNameThenId.ParseToken(byNameThenId.FormatToken(row)) is { Key: "abc", TieBreaker: "42" }, "composite cursor round trip");

		Guid guid = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
		CursorOptions<ProbeItem> byGuid = CursorOptions.Create<ProbeItem, Guid>(_ => Guid.Empty, _ => guid);
		Require(byGuid.ParseToken(byGuid.FormatToken(row))?.Key == "0f8fad5b-d9cb-469f-a165-70867728950e", "guid cursor");

		CursorOptions<ProbeItem> byRank = CursorOptions.Create<ProbeItem, ProbeRank>(_ => ProbeRank.Bronze, _ => ProbeRank.Gold);
		Require(byRank.ParseToken(byRank.FormatToken(row))?.Key == "Gold", "enum cursor");

		DateTimeOffset stamp = new(2026, 8, 9, 13, 45, 30, TimeSpan.Zero);
		CursorOptions<ProbeItem> byStamp = CursorOptions.Create<ProbeItem, DateTimeOffset>(_ => DateTimeOffset.MinValue, _ => stamp);
		Require(byStamp.ParseToken(byStamp.FormatToken(row))?.Key == "2026-08-09T13:45:30.0000000+00:00", "date cursor");

		// Continuation tokens: the binary format read back, signed with HMAC-SHA256, a forged one refused.
		var protector = new HmacCursorTokenProtector(new byte[32]);
		Require(ContinuationToken.Parse(ContinuationToken.ForOffset(40).Format()).Offset == 40, "offset token round trip");
		Require(ContinuationToken.Parse(ContinuationToken.ForOffset(40).Format(protector), protector).Offset == 40, "signed offset token");
		Require(Throws<CursorTokenException>(() => ContinuationToken.Parse(ContinuationToken.ForOffset(40).Format(), protector)), "unsigned token refused");
		Require(byNameThenId.ParseToken(byNameThenId.FormatToken(row, protector), protector) is { Key: "abc", TieBreaker: "42" }, "signed cursor");

		string signedToken = ContinuationToken.ForOffset(40).Format(protector);
		string tamperedToken = (signedToken[0] == 'A' ? 'B' : 'A') + signedToken[1..];
		Require(Throws<CursorTokenException>(() => ContinuationToken.Parse(tamperedToken, protector)), "tampered token refused");
		Require(Throws<CursorTokenException>(() => byNameThenId.ParseToken(byNameThenId.FormatToken(row), protector)), "unsigned cursor refused");

		// Page requests: the size clamped to the limits, the token read, zero refused.
		PageRequest page = Pagination.FromRequest(5000, ContinuationToken.ForOffset(40).Format(), new PaginationLimits());
		Require(page.PageSize == 1000 && page.GetOffset() == 40, "page request");
		Require(Throws<PageSizeOutOfRangeException>(() => Pagination.FromRequest(0, null, new PaginationLimits())), "page size refused");

		// An in-memory query: the total left unknown on request, the next-page token signed and read back by the same protector.
		List<ProbeItem> rows =
		[
			new() { Id = 3, Name = "b" },
			new() { Id = 2, Name = "a" },
			new() { Id = 1, Name = "b" },
			new() { Id = 4, Name = "a" },
			new() { Id = 5, Name = "c" }
		];

		Pagination unknownTotal = await Query(rows).Take(2)
			.ToAsyncPagedEnumerable(cursorOptions: null, new PaginationOptions { SkipTotal = true }).GetPaginationAsync().ConfigureAwait(false);
		Require(unknownTotal.TotalCount is null && unknownTotal.ContinuationToken is not null
			&& ContinuationToken.Parse(unknownTotal.ContinuationToken).Offset == 2, "skipped total, next page proven by the look-ahead row");

		// The last page of an unknown total: no row follows it, so no token; its rows are read once, with the pagination.
		IAsyncPagedEnumerable<ProbeItem> lastPage = Query(rows).Skip(4).Take(2)
			.ToAsyncPagedEnumerable(cursorOptions: null, new PaginationOptions { SkipTotal = true });
		int lastRows = 0;
		await foreach (ProbeItem _ in lastPage.ConfigureAwait(false))
		{
			lastRows++;
		}

		Require(lastRows == 1 && (await lastPage.GetPaginationAsync().ConfigureAwait(false)).ContinuationToken is null,
			"skipped total, last page without a token");

		Pagination signedPage = await Query(rows).Take(2)
			.ToAsyncPagedEnumerable(cursorOptions: null, new PaginationOptions { Protector = protector }).GetPaginationAsync().ConfigureAwait(false);
		Require(signedPage.TotalCount == 5 && signedPage.ContinuationToken is not null
			&& ContinuationToken.Parse(signedPage.ContinuationToken, protector).Offset == 2, "signed offset page token");

		// A keyset page in memory: three pages of two rows in key order, each read through the token of the one before;
		// the last page has no token.
		PaginationOptions signed = new() { Protector = protector };
		List<int> ids = [];
		ContinuationToken? applied = null;
		string? lastToken = "start";
		for (int pageNumber = 0; pageNumber < 3; pageNumber++)
		{
			IAsyncPagedEnumerable<ProbeItem> keyset = Query(rows).Take(2)
				.ToAsyncPagedEnumerable(byNameThenId.WithAppliedToken(applied), signed);
			await foreach (ProbeItem item in keyset.WithCancellation(CancellationToken.None).ConfigureAwait(false))
			{
				ids.Add(item.Id);
			}

			lastToken = (await keyset.GetPaginationAsync().ConfigureAwait(false)).ContinuationToken;
			applied = byNameThenId.ParseToken(lastToken, protector);
			Require(pageNumber == 2 || applied is not null, "keyset token");
		}

		Require(ids is [2, 4, 1, 3, 5], $"keyset order ({string.Join(", ", ids)})");
		Require(lastToken is null, "last keyset page has no token");
	}

	private static void ExerciseData()
	{
		// Scalar mapping is the reflection-free part of DataSqlMapper. Exercising it here is
		// what makes it verifiable: the trimmer removes what the probe never calls, so an
		// un-exercised path produces no warnings and no confidence.
		using (System.Data.Common.DbDataReader reader = SingleValueReader(typeof(long), 42L))
		{
			Require(new DataSqlMapper().MapToScalar<int>(reader) == 42, "scalar widening");
		}

		Guid guid = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
		using (System.Data.Common.DbDataReader reader = SingleValueReader(typeof(string), guid.ToString()))
		{
			Require(new DataSqlMapper().MapToScalar<Guid>(reader) == guid, "scalar guid from text");
		}

		Require(DbProviders.GetDialect("Microsoft.Data.SqlClient") == SqlDialect.SqlServer, "SQL Server dialect");
		Require(DbProviders.GetDialect("Microsoft.Data.Sqlite") == SqlDialect.SQLite, "SQLite dialect");
		Require(DbProviders.GetDialect("MySql.Data.MySqlClient") == SqlDialect.MySql, "MySQL dialect");
		Require(DbProviders.GetDialect("Npgsql") == SqlDialect.PostgreSql, "PostgreSQL dialect");
		Require(DbProviders.GetDialect("Oracle.ManagedDataAccess.Client") == SqlDialect.Oracle, "Oracle dialect");
	}

	/// <summary>
	/// Exercises the predicate-composition surface added to <see cref="DataQueryBuilder{TData}"/>,
	/// which had never been through the gate.
	/// </summary>
	/// <remarks>
	/// The single-parameter <c>Where</c>/<c>OrWhere</c>/<c>WhereNot</c> overloads are composed here; the joined-entity
	/// overloads, SQL translation and execution run in the <c>data-sqlite</c> stage, against SQLite.
	/// </remarks>
	private static void ExerciseDataPredicates()
	{
		DataQuery<ProbeRow, ProbeRow> query = DataQuery.For<ProbeRow>()
			.Where(row => row.Id > 0)
			.OrWhere(row => row.Name == "probe")
			.WhereNot(row => row.Name == null)
			.OrderBy(row => row.Id)
			.Skip(5)
			.Take(10)
			.Build();

		Require(query.Predicate is not null, "query predicate composed");
		Require(query.Skip == 5, "query skip");
		Require(query.Take == 10, "query take");
	}

	/// <summary>
	/// Exercises compiled queries up to the point where SQL would be produced: the argument
	/// placeholders, paging markers, <c>Bind</c>, and the three ways an argument type comes to exist.
	/// </summary>
	/// <remarks>
	/// Three paths matter here, because each reaches the argument type differently: the generic
	/// <see cref="DataQueryArgs{T1}"/> holder, a <c>[DataQueryArgs]</c> record whose plumbing the
	/// generator emitted, and a record registered by hand through
	/// <see cref="DataQueryArgs.Register{TArgs}(Func{TArgs}, string[])"/>. None of them reflects on
	/// the type; the gate confirms the trimmer keeps what the registrations reach. SQL translation and execution run
	/// in the <c>data-sqlite</c> stage.
	/// </remarks>
	private static void ExerciseCompiledQueries()
	{
		CompiledDataQuery<ProbeRow, int, int, ProbeRow> generic =
			DataQuery.Compile<ProbeRow, int, int, ProbeRow>(args =>
				DataQuery.For<ProbeRow>().Where(row => row.Id > args.Value1).OrderBy(row => row.Id).Take(args.Value2).Build());
		IBoundDataQuery<ProbeRow, ProbeRow> boundGeneric = generic.Bind(3, 25);
		Require(DataQueryArgs.IsPagingMarker(generic.Template.Take!.Value), "generic holder: take is a marker");
		Require(boundGeneric.Take == 25, "generic holder: bound take");

		CompiledDataQuery<ProbeRow, ProbeFilter, ProbeRow> generated =
			DataQuery.Compile<ProbeRow, ProbeFilter, ProbeRow>(args =>
				DataQuery.For<ProbeRow>().Where(row => row.Id > args.MinId && row.Name == args.Name).Page(args.PageIndex, args.PageSize).Build());
		IBoundDataQuery<ProbeRow, ProbeRow> boundGenerated = generated.Bind(new ProbeFilter(1, "probe", 2, 10));
		Require(boundGenerated.Skip == 20, "generated args: page offset");
		Require(boundGenerated.Take == 10, "generated args: page size");
		Require(new ProbeFilter(1, "probe", 2, 10).ReadSlots().Length == 4, "generated args: ReadSlots");

		DataQueryArgs.Register<ProbeManualArgs>(
			static () => new ProbeManualArgs(DataQueryArgs.PagingMarker(0), DataQueryArgs.PagingMarker(1)),
			nameof(ProbeManualArgs.Id), nameof(ProbeManualArgs.Offset));
		CompiledDataQuery<ProbeRow, ProbeManualArgs, ProbeRow> manual =
			DataQuery.Compile<ProbeRow, ProbeManualArgs, ProbeRow>(args =>
				DataQuery.For<ProbeRow>().Where(row => row.Id == args.Id).Skip(args.Offset).Build());
		IBoundDataQuery<ProbeRow, ProbeRow> boundManual = manual.Bind(new ProbeManualArgs(7, 40));
		Require(boundManual.Skip == 40, "manual args: bound skip");

		int customerId = 9;
		Require(DataQuerySource.Table("vw_probe", schema: "dbo") is not null, "source: table");
		Require(DataQuerySource.Raw($"dbo.GetRows({customerId})") is not null, "source: raw");
		Require(DataQuerySource.Subquery(generic.Template) is not null, "source: subquery");
		Require(DataQuery.For<ProbeRow>(DataQuerySource.Table("vw_probe")).Build().Source is not null, "source: attached to query");
	}

	/// <summary>
	/// Round-trips <c>Optional&lt;T&gt;</c> over value types through the converter factory.
	/// </summary>
	/// <remarks>
	/// Constructing a converter for <c>Optional&lt;T&gt;</c> with <c>MakeGenericType</c> would be safe
	/// for reference types — they share one canonical instantiation — but would throw under AOT for a
	/// value type that was never statically reachable. Value types are therefore the whole point of this
	/// stage; a reference-type-only exercise would pass either way.
	/// </remarks>
	private static void ExerciseOptionalJson()
	{
		JsonSerializerOptions options = new()
		{
			Converters = { new OptionalJsonConverterFactory() },
			TypeInfoResolver = OptionalJsonContext.Default
		};

		Require(RoundTrip(Optional.Some(42), options).Value == 42, "optional int round-trip");
		Require(RoundTrip(Optional.Some(true), options).Value, "optional bool round-trip");

		Guid guid = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
		Require(RoundTrip(Optional.Some(guid), options).Value == guid, "optional guid round-trip");

		DateTime moment = new(2026, 8, 17, 12, 0, 0, DateTimeKind.Utc);
		Require(RoundTrip(Optional.Some(moment), options).Value == moment, "optional datetime round-trip");

		Require(RoundTrip(Optional.Empty<int>(), options).IsEmpty, "optional empty round-trip");
	}

	/// <remarks>
	/// The <see cref="JsonTypeInfo{T}"/> is resolved from the options rather than passing the options
	/// straight to <c>JsonSerializer</c>: the plain overloads are annotated IL2026/IL3050 and would put
	/// the probe's own warnings into the log it exists to keep empty. Resolving the type info also proves
	/// the resolver chain really covers these types, which is the property under test.
	/// </remarks>
	private static Optional<T> RoundTrip<T>(Optional<T> value, JsonSerializerOptions options)
	{
		JsonTypeInfo<Optional<T>> typeInfo = (JsonTypeInfo<Optional<T>>)options.GetTypeInfo(typeof(Optional<T>));

		return JsonSerializer.Deserialize(JsonSerializer.Serialize(value, typeInfo), typeInfo);
	}

	/// <summary>
	/// Exercises the explicit registration surface of the validation library and a query
	/// evaluation, which compiles an expression tree.
	/// </summary>
	/// <remarks>
	/// <c>Expression&lt;TDelegate&gt;.Compile()</c> is not annotated <c>RequiresDynamicCode</c> — under
	/// AOT it falls back to the interpreter rather than emitting IL — but that is a claim worth holding
	/// the gate to rather than taking on trust, hence the evaluation below.
	/// The assembly-scanning <c>AddXValidators</c> overload is annotated and deliberately skipped.
	/// </remarks>
	private static void ExerciseValidations()
	{
		ServiceCollection services = new();
		// Generated: ProbeOrder is validated by its attributes, without reflection.
		_ = services.AddXAotProbeValidators();

		using ServiceProvider provider = services.BuildServiceProvider();
		using IServiceScope scope = provider.CreateScope();
		IValidator validator = scope.ServiceProvider.GetRequiredService<IValidatorProvider>().GetRequiredValidator(typeof(ProbeOrder));
		// The rule runs once the attributes pass; the audit, marked [RunsAfterFailedAttributes], runs anyway.
		Require(validator.Validate(new ProbeOrder()).Count == 3, "attribute errors and the audit, without the rule");
		Require(validator.Validate(new ProbeOrder { Name = "probe", Quantity = 7 }).Count == 1, "the rule runs once the attributes pass");
		Require(validator.Validate(new ProbeOrder { Name = "probe", Quantity = 3 }).Count == 0, "valid order");

		// Registered with AddXReplacingValidator: the validator reports, the attribute validator does not.
		IValidator line = scope.ServiceProvider.GetRequiredService<IValidatorProvider>().GetRequiredValidator(typeof(ProbeLine));
		IReadOnlyCollection<ValidationResult> lineErrors = line.Validate(new ProbeLine());
		Require(lineErrors.Count == 1 && lineErrors.Single().ErrorMessage == "line rule", "the replacing validator alone reports");

		Specification<ProbeRow> positive = new(row => row.Id > 0);
		Require(positive.IsSatisfiedBy(new ProbeRow { Id = 1, Name = "probe" }), "query satisfied");
		Require(!positive.IsSatisfiedBy(new ProbeRow { Id = 0, Name = "probe" }), "query not satisfied");
	}

	private static System.Data.Common.DbDataReader SingleValueReader(
		[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(
			System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicFields
			| System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicProperties)] Type columnType,
		object value)
	{
		DataTable table = new();
		_ = table.Columns.Add("Value", columnType);
		_ = table.Rows.Add(value);

		DataTableReader reader = new(table);
		_ = reader.Read();
		return reader;
	}

	private static async Task ExerciseRestsAsync()
	{
		RestClientOptions options = new();
		Require(options.Logging.MaxLoggedBodyLength > 0, "rest client options defaults");

		// Both composers serialize through JSON metadata, not reflection-based serialization behind unconditional
		// IL2026/IL3050 suppressions; this is the exercise that proves it under AOT.
		RestRequestContext stringContext = new()
		{
			Request = new ProbeStringRequest(),
			Attribute = new RestPostAttribute("/probe")
			{
				Location = RestSettings.Location.Body,
				BodyFormat = RestSettings.BodyFormat.String
			},
			Message = new HttpRequestMessage(),
		};

		await new RestStringComposer(new ProbeSerializerContext())
			.ComposeAsync(stringContext).ConfigureAwait(false);

		string stringBody = await stringContext.Message.Content!.ReadAsStringAsync().ConfigureAwait(false);
		Require(stringBody.Contains("first", StringComparison.Ordinal), "rest string body");

		var patchRequest = new ProbePatchRequest();
		patchRequest.PatchOperations.Add(new PatchOperation("replace", "/count") { Value = 42 });

		RestRequestContext patchContext = new()
		{
			Request = patchRequest,
			Attribute = new RestPatchAttribute("/probe"),
			Message = new HttpRequestMessage(),
		};

		await new RestPatchComposer(new ProbeSerializerContext()).ComposeAsync(patchContext).ConfigureAwait(false);

		string patchBody = await patchContext.Message.Content!.ReadAsStringAsync().ConfigureAwait(false);
		Require(patchBody.Contains("\"value\":42", StringComparison.Ordinal), "rest patch body");

		// Requests completed by the RestRequestGenerator (partial, [RestGet]) sent through RestClient over a stub handler:
		// the attribute and the stream deserializer come from generated code, nothing is read by reflection.
		ServiceCollection services = new();
		services.AddSingleton<IJsonSerializerContext>(new ProbeSerializerContext());
		services.AddXRestAttributeProvider().AddXRestRequestFactory().AddXRestResponseFactory()
			.AddXRestRequestComposers().AddXRestResponseComposers();
		services.AddXRestClient<RestClient>((_, http) => http.BaseAddress = new Uri("http://probe/"))
			.ConfigurePrimaryHttpMessageHandler(() => new ProbeRestHandler());
		await using ServiceProvider provider = services.BuildServiceProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IRestClient client = scope.ServiceProvider.GetRequiredService<IRestClient>();

		using RestResponse item = await client.SendAsync(new ProbeGetItemRequest()).ConfigureAwait(false);
		Require(item.Result.GetObjectValue() is ProbeItem { Name: "first" }, "rest generated request");

		using RestResponse stream = await client.SendAsync(new ProbeStreamItemsRequest()).ConfigureAwait(false);
		int count = 0;
		if (stream.Result.GetObjectValue() is IAsyncEnumerable<ProbeItem?> items)
		{
			await foreach (ProbeItem? _ in items.ConfigureAwait(false))
			{
				count++;
			}
		}

		Require(count == 2, "rest generated stream request");

		// The pagination is asked for before the items: reading the header does not consume them, so no item is lost.
		using RestResponse paged = await client.SendAsync(new ProbePagedItemsRequest()).ConfigureAwait(false);
		var pagedItems = (IAsyncPagedEnumerable<ProbeItem?>)paged.Result.GetObjectValue()!;
		Pagination pagination = await pagedItems.GetPaginationAsync().ConfigureAwait(false);
		int pagedCount = 0;
		await foreach (ProbeItem? _ in pagedItems.WithCancellation(default).ConfigureAwait(false))
		{
			pagedCount++;
		}

		Require(pagination.TotalCount == 2 && pagedCount == 2, "rest generated paged request");

		// The production paths an AOT application reaches: a token provider for a secured POST, the correlation
		// headers, an idempotency key kept across a retry, and a binary body read under the idle timeout.
		ServiceCollection secured = new();
		secured.AddSingleton<IJsonSerializerContext>(new ProbeSerializerContext());
		secured.AddXRestRequestComposers().AddXRestResponseComposers();
		secured.ConfigureXRestClientOptions(options => options.Retry = new RestRetryOptions
		{
			MaxRetryAttempts = 1,
			Delay = TimeSpan.Zero,
			JitterFactor = 0,
			IdempotencyKeyHeader = "Idempotency-Key"
		});
		ProbeSecuredHandler securedHandler = new();
		secured.AddXRestClientWithResilience((_, http) => http.BaseAddress = new Uri("http://probe/"))
			.ConfigurePrimaryHttpMessageHandler(() => securedHandler)
			.AddXRestTokenProvider<ProbeTokenProvider>();
		await using ServiceProvider securedProvider = secured.BuildServiceProvider();
		IRestClient securedClient = securedProvider.GetRequiredService<IRestClient>();

		using (new AsyncLocalCorrelationContextAccessor().BeginScope(new CorrelationContext { CorrelationId = "probe-correlation" }))
		{
			using RestResponse created = await securedClient.SendAsync(new ProbeCreateRequest()).ConfigureAwait(false);
			Require(created.Result.StatusCode == System.Net.HttpStatusCode.Created, "rest secured post");
		}

		Require(securedHandler.Authorizations is ["Bearer probe-token", "Bearer probe-token"], "rest token provider");
		Require(securedHandler.Correlations is ["probe-correlation", "probe-correlation"], "rest correlation header");
		Require(securedHandler.IdempotencyKeys is [{ Length: > 0 } first, var second] && first == second, "rest idempotency key");

		using RestResponse download = await securedClient.SendAsync(new ProbeDownloadRequest()).ConfigureAwait(false);
		Stream body = (Stream)download.Result.GetObjectValue()!;
		using var downloaded = new MemoryStream();
		await body.CopyToAsync(downloaded).ConfigureAwait(false);
		Require(body.GetType().Name == "RestIdleTimeoutStream" && downloaded.Length == 3, "rest binary body under the idle timeout");
	}

	private static async Task ExerciseAspNetCoreAsync()
	{
		ServiceCollection services = new();
		services.AddLogging();
		services.AddProblemDetails();
		services.AddSingleton<IWebHostEnvironment>(new ProbeEnvironment());

		await using ServiceProvider provider = services.BuildServiceProvider();

		DefaultHttpContext failing = CreateHttpContext(provider);
		ResultMiddleware middleware = new(NullLoggerFactory.Instance, provider.GetRequiredService<IProblemDetailsService>());
		await middleware.InvokeAsync(failing, static _ => throw new KeyNotFoundException("no probe 42")).ConfigureAwait(false);
		Require(failing.Response.StatusCode == StatusCodes.Status500InternalServerError, "result middleware status");
		Require((await ReadBodyAsync(failing).ConfigureAwait(false)).Contains("\"status\":500", StringComparison.Ordinal), "result middleware problem body");

		DefaultHttpContext notFound = CreateHttpContext(provider);
		await middleware.InvokeAsync(notFound, static _ => throw new System.Results.ResultException(System.Results.Result.Failure(HttpStatusCode.NotFound))).ConfigureAwait(false);
		Require(notFound.Response.StatusCode == StatusCodes.Status404NotFound, "result exception status");
		Require((await ReadBodyAsync(notFound).ConfigureAwait(false)).Contains("\"status\":404", StringComparison.Ordinal), "result exception problem body");

		DefaultHttpContext invalid = CreateHttpContext(provider);
		bool endpointRan = false;
		ResultEndpointValidator validator = new(new ProbeValidatorProvider());
		object? outcome = await validator.ValidateAsync(
			new DefaultEndpointFilterInvocationContext(invalid, new ProbeValidatedArgument()),
			_ =>
			{
				endpointRan = true;
				return ValueTask.FromResult<object?>("endpoint");
			}).ConfigureAwait(false);

		Require(!endpointRan, "endpoint validator stops the endpoint");
		Require(outcome is IResult, "endpoint validator returns a response");
		await ((IResult)outcome!).ExecuteAsync(invalid).ConfigureAwait(false);
		Require(invalid.Response.StatusCode == StatusCodes.Status400BadRequest, "endpoint validator status");
		Require((await ReadBodyAsync(invalid).ConfigureAwait(false)).Contains("Name is required.", StringComparison.Ordinal), "endpoint validator body");

		static DefaultHttpContext CreateHttpContext(IServiceProvider services)
		{
			DefaultHttpContext context = new() { RequestServices = services };
			context.Response.Body = new MemoryStream();
			return context;
		}

		static async Task<string> ReadBodyAsync(HttpContext context)
		{
			context.Response.Body.Position = 0;
			using StreamReader reader = new(context.Response.Body, Encoding.UTF8, leaveOpen: true);
			return await reader.ReadToEndAsync().ConfigureAwait(false);
		}
	}

	/// <summary>
	/// An idempotent command on in-memory SQLite: the generated registration closes the idempotency and unit-of-work
	/// behaviors, <c>DataIdempotencyStore</c> stores the response serialized with its source-generated
	/// <c>JsonTypeInfo</c>, a second send with the key replays it, and the purge keeps the entry while it lives and
	/// removes it once it expired.
	/// </summary>
	private static async Task ExerciseIdempotencySqliteAsync()
	{
		const string ConnectionString = "Data Source=aotprobe-idempotency;Mode=Memory;Cache=Shared";

		await using SqliteConnection keepAlive = new(ConnectionString);
		await keepAlive.OpenAsync().ConfigureAwait(false);
		await using (SqliteCommand create = keepAlive.CreateCommand())
		{
			create.CommandText = IdempotencyTableScripts.GetCreateTableScript(SqlDialect.SQLite);
			await create.ExecuteNonQueryAsync().ConfigureAwait(false);
		}

		DbProviders.RegisterIfNotExists("Microsoft.Data.Sqlite", SqliteFactory.Instance);
		ProbeClock clock = new(new DateTimeOffset(2026, 11, 10, 12, 0, 0, TimeSpan.Zero));
		ServiceCollection services = new();
		services.AddSingleton<TimeProvider>(clock);
		services.AddSingleton<ProbeCalls>();
		services.AddXData(data => data.UseSqlite(ConnectionString));
		services.AddXJsonSerializerOptions(options =>
			options.SerializerOptions.TypeInfoResolverChain.Insert(0, ProbeIdempotencyJsonContext.Default));
		services.AddXDataIdempotencyStore();
		services.AddXMediator();
		services.AddXAotProbeHandlers();
		await using ServiceProvider provider = services.BuildServiceProvider();

		Result<int> first =
			await SendAsync(new ProbeChargeRequest(21) { IdempotencyKey = "charge-1" }).ConfigureAwait(false);
		Result<int> replay =
			await SendAsync(new ProbeChargeRequest(21) { IdempotencyKey = "charge-1" }).ConfigureAwait(false);
		ProbeCalls calls = provider.GetRequiredService<ProbeCalls>();
		Require(
			first.Value == 42 && replay.Value == 42 && replay.StatusCode == HttpStatusCode.Created,
			"idempotency: the replay returns the stored response");
		Require(calls.Charges == 1, $"idempotency: the handler ran once ({calls.Charges})");

		// A live entry survives the purge; once expired, it goes.
		int kept = await PurgeAsync().ConfigureAwait(false);
		Require(kept == 0, $"idempotency: the live entry is kept by the purge ({kept})");

		clock.Advance(TimeSpan.FromHours(25));
		int purged = await PurgeAsync().ConfigureAwait(false);
		Require(purged == 1, $"idempotency: the expired entry is purged ({purged})");

		async Task<int> PurgeAsync()
		{
			await using AsyncServiceScope scope = provider.CreateAsyncScope();
			return await scope.ServiceProvider.GetRequiredService<IIdempotencyStore>()
				.PurgeExpiredAsync(100, CancellationToken.None).ConfigureAwait(false);
		}

		async Task<Result<int>> SendAsync(ProbeChargeRequest request)
		{
			await using AsyncServiceScope scope = provider.CreateAsyncScope();
			return await scope.ServiceProvider.GetRequiredService<IMediator>()
				.SendAsync<ProbeChargeRequest, Result<int>>(request).ConfigureAwait(false);
		}
	}

	/// <summary>
	/// The built-in behaviors (exception, authorization, caching) with value-type responses — a request, a stream and a
	/// paged stream of <see cref="int"/> — registered through the closed overloads, then through the generated
	/// <c>AddXAotProbeHandlers</c>.
	/// </summary>
	/// <remarks>Value types are the point: a behavior closed over a value-type response is a distinct instantiation
	/// under Native AOT, which a reference-type-only exercise would never reach.</remarks>
	private static async Task ExerciseHandlerBehaviorsAsync()
	{
		ServiceCollection closed = new();
		closed.AddXRequestHandler<ProbeQuoteRequest, int, ProbeQuoteHandler>();
		closed.AddXRequestHandler<ProbeAdminRequest, int, ProbeAdminHandler>();
		closed.AddXStreamRequestHandler<ProbeCountRequest, int, ProbeCountHandler>();
		closed.AddXStreamPagedRequestHandler<ProbeCountPagedRequest, int, ProbeCountPagedHandler>();
		closed.AddXRequestHandlerException<ProbeQuoteRequest, int, ProbeQuoteRecovery>();
		closed.AddXStreamRequestHandlerException<ProbeCountRequest, int, ProbeCountRecovery>();
		closed.AddXStreamPagedRequestHandlerException<ProbeCountPagedRequest, int, ProbeCountPagedRecovery>();
		closed.AddXExceptionBehavior<ProbeQuoteRequest, int>();
		closed.AddXStreamExceptionBehavior<ProbeCountRequest, int>();
		closed.AddXStreamPagedExceptionBehavior<ProbeCountPagedRequest, int>();
		closed.AddXAuthorizationBehavior<ProbeQuoteRequest, int>();
		closed.AddXAuthorizationBehavior<ProbeAdminRequest, int>();
		closed.AddXStreamAuthorizationBehavior<ProbeCountRequest, int>();
		closed.AddXStreamPagedAuthorizationBehavior<ProbeCountPagedRequest, int>();
		closed.AddXCachingBehavior<ProbeQuoteRequest, int>();
		await ExerciseBehaviorsAsync(closed, "closed overloads").ConfigureAwait(false);

		ServiceCollection generated = new();
		generated.AddXAotProbeHandlers();
		await ExerciseBehaviorsAsync(generated, "generated registration").ConfigureAwait(false);

		static async Task ExerciseBehaviorsAsync(ServiceCollection services, string how)
		{
			services.AddXMediator();
			services.AddMemoryCache();
			services.AddSingleton<ProbeCalls>();
			services.AddSingleton<IPipelinePrincipalAccessor, ProbePrincipalAccessor>();

			await using ServiceProvider provider = services.BuildServiceProvider();
			await using AsyncServiceScope scope = provider.CreateAsyncScope();
			IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
			ProbeCalls calls = provider.GetRequiredService<ProbeCalls>();
			ProbePrincipalAccessor principal = (ProbePrincipalAccessor)provider.GetRequiredService<IPipelinePrincipalAccessor>();

			Require(await mediator.SendAsync<ProbeQuoteRequest, int>(new ProbeQuoteRequest(21)).ConfigureAwait(false) == 42, $"{how}: int response");
			Require(await mediator.SendAsync<ProbeQuoteRequest, int>(new ProbeQuoteRequest(21)).ConfigureAwait(false) == 42, $"{how}: cached int response");
			// The resolver path (SendAsync<TResponse>) is its own value-type instantiation.
			Require(await mediator.SendAsync<int>(new ProbeQuoteRequest(21)).ConfigureAwait(false) == 42, $"{how}: int response through the resolver");
			Require(calls.Quotes == 1, $"{how}: the later calls are served from the cache ({calls.Quotes} handler calls)");
			provider.GetRequiredService<IRequestCache>().Remove<ProbeQuoteRequest>("21");
			Require(
				await mediator.SendAsync<ProbeQuoteRequest, int>(new ProbeQuoteRequest(21)).ConfigureAwait(false) == 42
					&& calls.Quotes == 2,
				$"{how}: a removed entry runs the handler again ({calls.Quotes} handler calls)");
			Require(await mediator.SendAsync<ProbeQuoteRequest, int>(new ProbeQuoteRequest(0)).ConfigureAwait(false) == -1, $"{how}: exception recovered as a value");

			try
			{
				_ = await mediator.SendAsync<ProbeAdminRequest, int>(new ProbeAdminRequest()).ConfigureAwait(false);
				Require(false, $"{how}: a request requiring a missing role was authorized");
			}
			catch (UnauthorizedAccessException)
			{
			}

			// Each stream call must go through the authorization behavior (it reads the principal) and, failing, through
			// the exception behavior (the recovered -1 ends the sequence).
			int reads = principal.Reads;
			Require(await ToListAsync(mediator.CreateStreamAsync<ProbeCountRequest, int>(new ProbeCountRequest(Fail: false))).ConfigureAwait(false) is [1, 2, 3], $"{how}: int stream");
			Require(principal.Reads > reads, $"{how}: the int stream was authorized");
			Require(await ToListAsync(mediator.CreateStreamAsync<ProbeCountRequest, int>(new ProbeCountRequest(Fail: true))).ConfigureAwait(false) is [1, 2, -1], $"{how}: failing int stream recovered");

			reads = principal.Reads;
			await using (IAsyncPagedEnumerable<int> paged = mediator.CreateStreamPagedAsync<ProbeCountPagedRequest, int>(new ProbeCountPagedRequest(Fail: false)))
			{
				Require((await paged.GetPaginationAsync().ConfigureAwait(false)).TotalCount == 3, $"{how}: int paged pagination");
				Require(await ToListAsync(paged).ConfigureAwait(false) is [1, 2, 3], $"{how}: int paged items");
			}

			Require(principal.Reads > reads, $"{how}: the int paged stream was authorized");
			await using (IAsyncPagedEnumerable<int> failed = mediator.CreateStreamPagedAsync<ProbeCountPagedRequest, int>(new ProbeCountPagedRequest(Fail: true)))
			{
				Require(await ToListAsync(failed).ConfigureAwait(false) is [-1], $"{how}: failing int paged stream recovered");
			}
		}

		static async Task<List<int>> ToListAsync(IAsyncEnumerable<int> source)
		{
			List<int> items = [];
			await foreach (int item in source.ConfigureAwait(false))
			{
				items.Add(item);
			}

			return items;
		}
	}

	/// <summary>
	/// Xpandables.Data end to end on SQLite: <c>AddXData</c>, a <c>[DataRecord]</c> inserted, queried, projected through a
	/// constructor and updated with a stale <c>[ConcurrencyCheck]</c> version, SQL built (<c>BuildSelect</c>,
	/// <c>BuildCount</c>) and executed with <see cref="decimal"/> predicates and selectors, a join filtered through the
	/// joined-entity overloads, a joined transaction with a savepoint, and the <c>Xpandables.Data</c> activity source
	/// and meter.
	/// </summary>
	/// <summary>
	/// The event store on SQLite: an append, the stream's version (its compiled head, a constructor projection) and a read
	/// of the stream back.
	/// </summary>
	private static async Task ExerciseEventStoreSqliteAsync()
	{
		const string ConnectionString = "Data Source=aotprobe-events;Mode=Memory;Cache=Shared";

		await using SqliteConnection keepAlive = new(ConnectionString);
		await keepAlive.OpenAsync().ConfigureAwait(false);
		await using (SqliteCommand create = keepAlive.CreateCommand())
		{
			create.CommandText = new System.Events.Data.Scripts.SqliteEventTableScripts().GetCreateAllTablesScript();
			await create.ExecuteNonQueryAsync().ConfigureAwait(false);
		}

		ServiceCollection services = new();
		services.AddOptions();
		services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
		services.AddXData(data => data.UseDataSource(SqliteFactory.Instance.CreateDataSource(ConnectionString), SqlDialect.SQLite));
		services.AddXAotProbeCacheTypes();
		services.AddXEventUpcaster<ProbeRenamedFromVersionOne>();
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = ProbeEventsJsonContext.Default }));
		services.AddXEventContextAccessor();
		services.AddXEventConverterProvider();
		services.AddXEventConverters();
		services.AddXEventStore();
		services.AddXInboxStore();   // the consumer of an integration event runs through the inbox
		services.AddSingleton<ProbeShippedLog>();
		services.AddXEventConsumer<ProbeShipped, ProbeShippedConsumer>(factory: null);
		services.AddXIntegrationEventReceiver();

		await using ServiceProvider provider = services.BuildServiceProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		System.Events.DomainEvents.IEventStore events = scope.ServiceProvider.GetRequiredService<System.Events.DomainEvents.IEventStore>();
		Guid id = Guid.CreateVersion7();
		int appendSpans = 0;
		using ActivityListener eventsListener = new()
		{
			ShouldListenTo = static source => source.Name == "Xpandables.Events",
			Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
			ActivityStopped = activity =>
			{
				if (activity.OperationName.StartsWith("append ", StringComparison.Ordinal))
				{
					Interlocked.Increment(ref appendSpans);
				}
			},
		};
		ActivitySource.AddActivityListener(eventsListener);

		await events.AppendToStreamAsync(new System.Events.DomainEvents.AppendRequest
		{
			StreamId = id,
			Events = [new ProbeDeposited { StreamId = id, Amount = 1m }, new ProbeDeposited { StreamId = id, Amount = 2m }],
		}).ConfigureAwait(false);
		Require(await events.GetStreamVersionAsync(id).ConfigureAwait(false) == 1, "event stream head");
		Require(appendSpans == 1, $"Xpandables.Events append span ({appendSpans})");
		await using (SqliteCommand traced = keepAlive.CreateCommand())
		{
			// The append span was current while the rows were written: both keep its traceparent.
			traced.CommandText = "SELECT COUNT(*) FROM \"EventDomain\" WHERE \"TraceParent\" IS NOT NULL";
			long stored = (long)(await traced.ExecuteScalarAsync().ConfigureAwait(false))!;
			Require(stored == 2, $"Xpandables.Events trace context stored ({stored})");
		}

		decimal total = 0;
		await foreach (System.Events.DomainEvents.EnvelopeResult envelope in events
			.ReadStreamAsync(new System.Events.DomainEvents.ReadStreamRequest { StreamId = id, FromVersion = 0, MaxCount = 0 })
			.ConfigureAwait(false))
		{
			total += ((ProbeDeposited)envelope.Event).Amount;
		}

		Require(total == 3m, "event stream read");

		// A payload stored at version 1 under the former name, read through the alias and the upcaster.
		var upcast = (ProbeRenamed)provider.GetRequiredService<System.Events.EventSerializer>()
			.Deserialize("Probe.Renamed.Old", 1, """{"StreamId":"0199b0a4-7c3e-7d2a-9f10-1a2b3c4d5e6f","Value":5}"""u8);
		Require(upcast.Amount == 5m, "event upcast through an alias");

		// An integration event handed over as a broker adapter does: read by its name, consumed in a scope of its own.
		var shipped = new ProbeShipped { Reference = "probe" };
		await provider.GetRequiredService<System.Events.IntegrationEvents.IIntegrationEventReceiver>()
			.ReceiveAsync(new System.Events.IntegrationEvents.IntegrationEventEnvelope
			{
				EventId = shipped.EventId,
				EventName = nameof(ProbeShipped),
				Payload = JsonSerializer.SerializeToUtf8Bytes(shipped, ProbeEventsJsonContext.Default.ProbeShipped),
				OccurredOn = shipped.OccurredOn,
			})
			.ConfigureAwait(false);
		Require(provider.GetRequiredService<ProbeShippedLog>().Received == "probe", "integration event received");

		// The global read: every committed event after a position, in commit order.
		List<System.Events.DomainEvents.EnvelopeResult> global = [];
		await foreach (System.Events.DomainEvents.EnvelopeResult envelope in events
			.ReadAllStreamsAsync(new System.Events.DomainEvents.ReadAllStreamsRequest())
			.ConfigureAwait(false))
		{
			global.Add(envelope);
		}

		Require(global.Count == 2 && global[0].Position < global[1].Position, "global read in commit order");
		Require(System.Events.DomainEvents.EventPosition.Parse(global[1].Position!.Value.ToString()) == global[1].Position, "event position round trip");
		string positionJson = JsonSerializer.Serialize(global[1].Position!.Value, ProbeEventsJsonContext.Default.EventPosition);
		Require(JsonSerializer.Deserialize(positionJson, ProbeEventsJsonContext.Default.EventPosition) == global[1].Position, "event position JSON round trip");

		// A named all-streams subscription: delivered from the beginning, its checkpoint saved and listed.
		IAsyncDisposable subscription = events.SubscribeToAllStreams(new System.Events.DomainEvents.SubscribeToAllStreamsRequest
		{
			Name = "probe",
			PollingInterval = TimeSpan.FromMilliseconds(20),
			OnEvent = static (_, _) => ValueTask.CompletedTask,
		});
		System.Events.DomainEvents.IEventSubscriptionStore subscriptions =
			scope.ServiceProvider.GetRequiredService<System.Events.DomainEvents.IEventSubscriptionStore>();
		var elapsed = System.Diagnostics.Stopwatch.StartNew();
		while ((await subscriptions.ListAsync().ConfigureAwait(false)).SingleOrDefault()?.Position != global[1].Position)
		{
			Require(elapsed.Elapsed < TimeSpan.FromSeconds(10), "subscription checkpoint saved");
			await Task.Delay(20).ConfigureAwait(false);
		}

		await subscription.DisposeAsync().ConfigureAwait(false);

		// A truncation needs a snapshot that covers the events it removes: without one it is refused.
		bool truncationRefused = false;
		try
		{
			await events.TruncateStreamAsync(new System.Events.DomainEvents.TruncateStreamRequest { StreamId = id, TruncateBeforeVersion = 1 })
				.ConfigureAwait(false);
		}
		catch (InvalidOperationException)
		{
			truncationRefused = true;
		}

		Require(truncationRefused && await events.GetStreamVersionAsync(id).ConfigureAwait(false) == 1, "a truncation without a snapshot is refused");

		// Snapshots pruned to the newest, which the stream is then read from.
		await events.AppendSnapshotAsync(new System.Events.DomainEvents.SnapshotEvent { OwnerId = id, StreamVersion = 0, BusinessVersion = 1, Memento = new ProbeMemento(1) })
			.ConfigureAwait(false);
		await events.AppendSnapshotAsync(new System.Events.DomainEvents.SnapshotEvent { OwnerId = id, StreamVersion = 1, BusinessVersion = 2, Memento = new ProbeMemento(3) })
			.ConfigureAwait(false);
		await events.PruneSnapshotsAsync(id, keep: 1).ConfigureAwait(false);
		System.Events.DomainEvents.StreamFromSnapshot fromSnapshot = await events.ReadFromLatestSnapshotAsync(id).ConfigureAwait(false);
		Require(fromSnapshot.Snapshot?.Event is System.Events.DomainEvents.ISnapshotEvent { Memento: ProbeMemento(3) } && fromSnapshot.Events.Count == 0,
			"snapshots pruned, the stream read from the newest");

		// A soft delete at the expected version leaves a tombstone: the stream refuses appends.
		await events.DeleteStreamAsync(new System.Events.DomainEvents.DeleteStreamRequest { StreamId = id, HardDelete = false, ExpectedVersion = 1 })
			.ConfigureAwait(false);
		bool refused = false;
		try
		{
			await events.AppendToStreamAsync(new System.Events.DomainEvents.AppendRequest
			{
				StreamId = id,
				Events = [new ProbeDeposited { StreamId = id, Amount = 3m }],
			}).ConfigureAwait(false);
		}
		catch (System.Events.DomainEvents.EventStreamDeletedException)
		{
			refused = true;
		}

		Require(refused, "a soft-deleted stream refuses appends");
	}

	/// <summary>
	/// The outbox relay on SQLite: an integration event enqueued with a partition key, claimed by the one-statement claim,
	/// delivered to the in-process receiver through the inbox (a second delivery is a duplicate, under the default inbox
	/// name), then the parked listing and one retention purge (the idempotency entries' purge of AspNetCore.Net included).
	/// </summary>
	private static async Task ExerciseRelaySqliteAsync()
	{
		const string ConnectionString = "Data Source=aotprobe-relay;Mode=Memory;Cache=Shared";

		await using SqliteConnection keepAlive = new(ConnectionString);
		await keepAlive.OpenAsync().ConfigureAwait(false);
		await using (SqliteCommand create = keepAlive.CreateCommand())
		{
			create.CommandText = new System.Events.Data.Scripts.SqliteEventTableScripts().GetCreateAllTablesScript()
				+ Environment.NewLine + IdempotencyTableScripts.GetCreateTableScript(SqlDialect.SQLite);
			await create.ExecuteNonQueryAsync().ConfigureAwait(false);
		}

		ServiceCollection services = new();
		services.AddOptions();
		services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
		services.AddSingleton<ProbeShippedLog>();
		services.AddXData(data => data.UseDataSource(SqliteFactory.Instance.CreateDataSource(ConnectionString), SqlDialect.SQLite));
		services.AddXAotProbeCacheTypes();
		services.AddXDataIdempotencyStore();   // registers the idempotency entries' retention purge
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = ProbeEventsJsonContext.Default }));
		services.AddXEventContextAccessor();
		services.AddXIntegrationEventEnricher();
		services.AddXEventConverterProvider();
		services.AddXEventConverters();
		services.AddXOutboxStore();
		services.AddXInboxStore();
		services.AddXEventPublisher();
		services.AddXIntegrationEventConsumer<ProbeShipped, ProbeShippedConsumer>();
		services.AddXScheduler();
		services.AddXEventRetention();

		await using ServiceProvider provider = services.BuildServiceProvider();
		var shipped = new ProbeShipped { Reference = "relayed", PartitionKey = "probe" };
		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			await scope.ServiceProvider.GetRequiredService<System.Events.IntegrationEvents.IOutboxStore>()
				.EnqueueAsync([shipped])
				.ConfigureAwait(false);
		}

		await provider.GetRequiredService<System.Events.IntegrationEvents.IScheduler>().ScheduleAsync().ConfigureAwait(false);
		ProbeShippedLog log = provider.GetRequiredService<ProbeShippedLog>();
		Require(log.Received == "relayed" && log.Count == 1, "relay delivery through the inbox");

		// The same event delivered again (a broker redelivery): the inbox answers DUPLICATE, the consumer does not run.
		await provider.GetRequiredService<System.Events.IntegrationEvents.IIntegrationEventReceiver>()
			.ReceiveAsync(new System.Events.IntegrationEvents.IntegrationEventEnvelope
			{
				EventId = shipped.EventId,
				EventName = nameof(ProbeShipped),
				Payload = JsonSerializer.SerializeToUtf8Bytes(shipped, ProbeEventsJsonContext.Default.ProbeShipped),
				OccurredOn = shipped.OccurredOn,
			})
			.ConfigureAwait(false);
		Require(log.Count == 1, "redelivery is a duplicate");

		await using (SqliteCommand consumer = keepAlive.CreateCommand())
		{
			consumer.CommandText = """SELECT "Consumer" FROM "EventInbox" """;
			Require((string?)await consumer.ExecuteScalarAsync().ConfigureAwait(false) == $"{typeof(ProbeShippedConsumer)} -> {typeof(ProbeShipped)}",
				"default inbox name");
		}

		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			IReadOnlyList<System.Events.IntegrationEvents.ParkedOutboxEvent> parked = await scope.ServiceProvider
				.GetRequiredService<System.Events.IntegrationEvents.IOutboxStore>()
				.ListParkedAsync(0, 10)
				.ConfigureAwait(false);
			Require(parked.Count == 0, "parked listing");
		}

		Require(await provider.GetRequiredService<System.Events.IntegrationEvents.EventRetentionService>().PurgeOnceAsync().ConfigureAwait(false),
			"retention purge");
	}


	private static async Task ExerciseDataSqliteAsync()
	{
		const string ConnectionString = "Data Source=aotprobe;Mode=Memory;Cache=Shared";

		int activities = 0;
		int measurements = 0;
		string? systemName = null;
		string? operationName = null;
		using ActivityListener activityListener = new()
		{
			ShouldListenTo = source => source.Name == "Xpandables.Data",
			Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
			ActivityStopped = activity =>
			{
				// Commits and rollbacks have spans of their own, without a duration point.
				if (activity.GetTagItem("db.operation.name") is "COMMIT" or "ROLLBACK")
				{
					return;
				}

				Interlocked.Increment(ref activities);
				systemName = activity.GetTagItem("db.system.name") as string;
				operationName = activity.GetTagItem("db.operation.name") as string;
			},
		};
		ActivitySource.AddActivityListener(activityListener);
		using MeterListener meterListener = new()
		{
			InstrumentPublished = static (instrument, listener) =>
			{
				if (instrument.Meter.Name == "Xpandables.Data")
				{
					listener.EnableMeasurementEvents(instrument);
				}
			},
		};
		// db.client.operation.duration, a Histogram<double>: one point per command.
		meterListener.SetMeasurementEventCallback<double>((_, _, _, _) => Interlocked.Increment(ref measurements));
		meterListener.Start();

		await using SqliteConnection keepAlive = new(ConnectionString);
		await keepAlive.OpenAsync().ConfigureAwait(false);
		await using (SqliteCommand create = keepAlive.CreateCommand())
		{
			create.CommandText =
				"CREATE TABLE ProbeDocs (Id INTEGER PRIMARY KEY, Title TEXT NOT NULL, Version INTEGER NOT NULL);" +
				"CREATE TABLE ProbeProducts (Id INTEGER PRIMARY KEY, Price REAL NOT NULL);";
			await create.ExecuteNonQueryAsync().ConfigureAwait(false);
		}

		DbProviders.RegisterIfNotExists("Microsoft.Data.Sqlite", SqliteFactory.Instance);
		Require(DbProviders.IsRegistered("Microsoft.Data.Sqlite"), "SQLite provider registered");
		ServiceCollection services = new();
		services.AddLogging();
		services.AddXData(data => data.UseSqlite(ConnectionString).ValidateOnStart().CommandTimeout(TimeSpan.FromSeconds(30)).ConnectionRelease(DataConnectionRelease.AfterCommand).AddRepository<ProbeDoc>().AddRepository<ProbeProduct>());
		services.AddXDataHealthCheck();
		// Validated: every AddXData registration is planned (and its constructor kept) under Native AOT.
		await using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
		await provider.GetRequiredService<Microsoft.Extensions.Options.IAsyncStartupValidator>().ValidateAsync().ConfigureAwait(false);
		Microsoft.Extensions.Diagnostics.HealthChecks.HealthReport health = await provider.GetRequiredService<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckService>().CheckHealthAsync().ConfigureAwait(false);
		Require(health.Status == Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Healthy, "data health check");
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IDataRepository<ProbeDoc> docs = scope.ServiceProvider.GetRequiredService<IDataRepository<ProbeDoc>>();
		IDataRepository<ProbeProduct> products = scope.ServiceProvider.GetRequiredService<IDataRepository<ProbeProduct>>();
		IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>();
		using (System.Data.Common.DbCommand timed = scope.ServiceProvider.GetRequiredService<IDataConnectionScope>().CreateCommand())
		{
			Require(timed.CommandTimeout == 30, "command timeout");
		}

		// A record inserted, read twice, projected through a constructor, then updated from a stale copy.
		await docs.InsertAsync(new ProbeDoc { Id = 1, Title = "one" }).ConfigureAwait(false);
		Require(scope.ServiceProvider.GetRequiredService<IDataConnectionScope>().Connection.State == ConnectionState.Closed, "connection released after the command");

		// An asynchronous callback registered on a transaction runs once it commits.
		bool committedRan = false;
		await using (IDataTransaction transaction = await scope.ServiceProvider.GetRequiredService<IDataConnectionScope>().BeginTransactionAsync().ConfigureAwait(false))
		{
			transaction.OnCommitted(async _ =>
			{
				await Task.Yield();
				committedRan = true;
			});
			await transaction.CommitAsync().ConfigureAwait(false);
		}

		Require(committedRan, "async after-commit callback");
		IDataQuery<ProbeDoc, ProbeDoc> byId = DataQuery.For<ProbeDoc>().Where(doc => doc.Id == 1).Build();
		ProbeDoc mine = await docs.QuerySingleAsync(byId).ConfigureAwait(false);
		ProbeDoc theirs = await docs.QuerySingleAsync(byId).ConfigureAwait(false);
		List<ProbeDocView> projected = await docs
			.QueryAsync(DataQuery.For<ProbeDoc>().Select(doc => new ProbeDocView(doc.Id, doc.Title)))
			.ToListAsync()
			.ConfigureAwait(false);
		Require(projected is [{ Id: 1, Title: "one" }], "constructor projection");

		theirs.Title = "theirs";
		await docs.UpdateAsync(theirs).ConfigureAwait(false);
		Require(theirs.Version == 1, "concurrency version advanced");
		mine.Title = "mine";
		try
		{
			await docs.UpdateAsync(mine).ConfigureAwait(false);
			Require(false, "a stale update succeeded");
		}
		catch (DBConcurrencyException)
		{
		}

		// Decimal predicates and selectors, translated (BuildSelect, BuildCount) and executed.
		await products.InsertAsync([new ProbeProduct { Id = 1, Price = 10m }, new ProbeProduct { Id = 2, Price = 20m }]).ConfigureAwait(false);
		// A computed value (threshold + 5m) is evaluated by the interpreter, not read as a constant.
		decimal threshold = 10m;
		List<decimal> doubled = await products
			.QueryAsync(DataQuery.For<ProbeProduct>().Where(product => product.Price > threshold + 5m).Select(product => product.Price * 2))
			.ToListAsync()
			.ConfigureAwait(false);
		Require(doubled is [40m], $"decimal predicate and selector ({string.Join(", ", doubled)})");
		Require(await products.CountAsync(DataQuery.For<ProbeProduct>().Where(product => product.Price > 15m).Build()).ConfigureAwait(false) == 1, "decimal count");

		// A compiled query, bound and executed: a decimal slot and a paging slot.
		CompiledDataQuery<ProbeProduct, decimal, int, ProbeProduct> pricedOver = DataQuery.Compile<ProbeProduct, decimal, int, ProbeProduct>(args =>
			DataQuery.For<ProbeProduct>().Where(product => product.Price > args.Value1).OrderBy(product => product.Id).Take(args.Value2).Build());
		List<ProbeProduct> bound = await products.QueryAsync(pricedOver.Bind(15m, 10)).ToListAsync().ConfigureAwait(false);
		Require(bound is [{ Id: 2 }], $"compiled query ({string.Join(", ", bound.Select(product => product.Id))})");
		Require(await products.CountAsync(pricedOver.Bind(5m, 10)).ConfigureAwait(false) == 2, "compiled count");

		// A compiled update, executed twice through its generated extension: the cached statement, a slot in the filter
		// and one in the computed value (product 2: 20 → 40 → 80), then with a generated [DataQueryArgs] type (→ 40).
		CompiledDataUpdate<ProbeProduct, int, decimal> reprice = DataUpdater.Compile<ProbeProduct, int, decimal>(args => (
			DataQuery.For<ProbeProduct>().Where(product => product.Id == args.Value1).Build(),
			DataUpdater.For<ProbeProduct>().SetProperty(product => product.Price, product => product.Price * args.Value2)));
		Require(await products.UpdateAsync(reprice, 2, 2m).ConfigureAwait(false) == 1, "compiled update");
		Require(await products.UpdateAsync(reprice, 2, 2m).ConfigureAwait(false) == 1, "compiled update, cached statement");
		CompiledDataUpdate<ProbeProduct, ProbeReprice> repriceTyped = DataUpdater.Compile<ProbeProduct, ProbeReprice>(args => (
			DataQuery.For<ProbeProduct>().Where(product => product.Id == args.Id).Build(),
			DataUpdater.For<ProbeProduct>().SetProperty(product => product.Price, product => product.Price * args.Factor)));
		Require(await products.UpdateAsync(repriceTyped.Bind(new ProbeReprice(2, 0.5m))).ConfigureAwait(false) == 1, "compiled update, typed arguments");
		Require(await products.CountAsync(DataQuery.For<ProbeProduct>().Where(product => product.Price == 40m).Build()).ConfigureAwait(false) == 1, "compiled update result");

		// A join filtered on the joined entity (merged onto the widest lambda's parameters) and on the root.
		await docs.InsertAsync(new ProbeDoc { Id = 2, Title = "two" }).ConfigureAwait(false);
		List<ProbeDoc> joinedDocs = await docs
			.QueryAsync(DataQuery.For<ProbeDoc>()
				.InnerJoin<ProbeProduct>((doc, product) => doc.Id == product.Id)
				.Where<ProbeProduct>((doc, product) => product.Price > 15m)
				.OrWhere(doc => doc.Id == 1)
				.OrderBy(doc => doc.Id)
				.Build())
			.ToListAsync()
			.ConfigureAwait(false);
		// (product.Price > 15) OR doc.Id = 1: both terms must survive the merge.
		Require(joinedDocs is [{ Id: 1 }, { Id: 2, Title: "two" }], $"joined query ({string.Join(", ", joinedDocs.Select(doc => doc.Id))})");

		// Several result sets of one raw command, read in order; then a command with its rows affected; SQLite has no procedures.
		await using (DataResultSets sets = await docs.QueryMultipleAsync(DataCommand.Text("SELECT 1 AS Id; SELECT 2 AS Id")).ConfigureAwait(false))
		{
			Require((await sets.ReadAsync(reader => reader.GetInt64(0)).ConfigureAwait(false)).Single() == 1, "multiple: first set");
			Require((await sets.ReadAsync(reader => reader.GetInt64(0)).ConfigureAwait(false)).Single() == 2, "multiple: second set");
			_ = await sets.CompleteAsync().ConfigureAwait(false);
		}

		// A DDL statement has no count of its own on SQLite (Microsoft.Data.Sqlite reports the last DML's): an UPDATE of both docs does.
		DataCommandResult executed = await docs.ExecuteAsync(DataCommand.Text("UPDATE ProbeDocs SET Title = Title")).ConfigureAwait(false);
		Require(executed.RowsAffected == 2, $"execute: data command ({executed.RowsAffected})");

		bool procedureRefused = false;
		try
		{
			_ = await docs.ExecuteProcedureAsync("probe").ConfigureAwait(false);
		}
		catch (NotSupportedException)
		{
			procedureRefused = true;
		}

		Require(procedureRefused, "procedure: not supported on SQLite");

		// A joined transaction: a participant shares the outer transaction; a savepoint of the outer transaction, taken
		// while the participant is open, rolls back its insert; the participant's commit does nothing and the outer
		// commit keeps the rest.
		await using (IDataTransaction outer = await unitOfWork.BeginTransactionAsync().ConfigureAwait(false))
		{
			await products.InsertAsync(new ProbeProduct { Id = 3, Price = 30m }).ConfigureAwait(false);
			await using (IDataTransaction joined = await unitOfWork.BeginTransactionAsync().ConfigureAwait(false))
			{
				Require(!ReferenceEquals(joined, outer) && joined.DbTransaction == outer.DbTransaction, "the participant shares the outer transaction");
				await using (IDataTransaction savepoint = await unitOfWork.ConnectionScope.BeginSavepointAsync("probe").ConfigureAwait(false))
				{
					await products.InsertAsync(new ProbeProduct { Id = 4, Price = 40m }).ConfigureAwait(false);
					await savepoint.RollbackAsync().ConfigureAwait(false);
				}

				await joined.CommitAsync().ConfigureAwait(false);
			}

			await outer.CommitAsync().ConfigureAwait(false);
		}

		// A participant's rollback marks the outer transaction rollback-only: its commit rolls back and throws.
		await using (IDataTransaction outer = await unitOfWork.BeginTransactionAsync().ConfigureAwait(false))
		{
			await products.InsertAsync(new ProbeProduct { Id = 5, Price = 50m }).ConfigureAwait(false);
			await using (IDataTransaction refused = await unitOfWork.BeginTransactionAsync().ConfigureAwait(false))
			{
				await refused.RollbackAsync().ConfigureAwait(false);
			}

			try
			{
				await outer.CommitAsync().ConfigureAwait(false);
				Require(false, "a transaction a participant rolled back was committed");
			}
			catch (InvalidOperationException exception) when (!exception.Message.StartsWith("AOT probe check failed", StringComparison.Ordinal))
			{
			}
		}

		// A row-locking read inside a transaction, filtered on the database's clock.
		await using (IDataTransaction locking = await unitOfWork.BeginTransactionAsync().ConfigureAwait(false))
		{
			List<ProbeProduct> claimed = await products
				.QueryAsync(DataQuery.For<ProbeProduct>()
					.Where(product => product.Id == 1 && DataFunctions.UtcNow() > new DateTime(2000, 1, 1))
					.ForUpdateSkipLocked()
					.Build())
				.ToListAsync()
				.ConfigureAwait(false);
			Require(claimed is [{ Id: 1 }], "row lock and database time");
			await locking.CommitAsync().ConfigureAwait(false);
		}

		// The whole work in one transaction, run again on a transient failure.
		int counted = await unitOfWork.ExecuteInTransactionAsync<IDataRepository<ProbeProduct>, int>(products, static async (repository, token) =>
			(int)await repository.CountAsync(DataQuery.For<ProbeProduct>().Build(), token).ConfigureAwait(false)).ConfigureAwait(false);
		Require(counted > 0, "ExecuteInTransactionAsync");

		List<int> ids = await products
			.QueryAsync(DataQuery.For<ProbeProduct>().OrderBy(product => product.Id).Select(product => product.Id))
			.ToListAsync()
			.ConfigureAwait(false);
		Require(ids is [1, 2, 3], $"joined transaction, savepoint and rollback-only participant ({string.Join(", ", ids)})");

		// An upsert: inserted, then updated by its key.
		Require(await products.UpsertAsync(new ProbeProduct { Id = 6, Price = 60m }).ConfigureAwait(false) == 1, "upsert: insert");
		Require(await products.UpsertAsync(new ProbeProduct { Id = 6, Price = 61m }).ConfigureAwait(false) == 1, "upsert: update");
		Require(await products.CountAsync(DataQuery.For<ProbeProduct>().Where(product => product.Id == 6 && product.Price == 61m).Build()).ConfigureAwait(false) == 1, "upsert result");

		// One span and one duration point per command, tagged with the OpenTelemetry database attributes.
		Require(activities > 0 && activities == measurements, $"Xpandables.Data telemetry ({activities} activities, {measurements} measurements)");
		Require(systemName == "sqlite" && operationName is "SELECT" or "INSERT" or "UPDATE" or "DELETE" or "MERGE", $"Xpandables.Data tags ({systemName}, {operationName})");
	}

	private static void Require(bool condition, string what)
	{
		if (!condition)
		{
			throw new InvalidOperationException($"AOT probe check failed: {what}.");
		}
	}

	// The warning is the BCL's, not the library's: Queryable.AsQueryable is annotated in .NET. An in-memory IQueryable is how a collection is paged in memory.
	[System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Queryable.AsQueryable is annotated RequiresDynamicCode/RequiresUnreferencedCode in the BCL; EnumerableQuery runs through the expression interpreter; the probe proves it works under Native AOT because the exercise runs in the published binary.")]
	[System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Queryable.AsQueryable is annotated RequiresDynamicCode/RequiresUnreferencedCode in the BCL; EnumerableQuery runs through the expression interpreter; the probe proves it works under Native AOT because the exercise runs in the published binary.")]
	private static IQueryable<ProbeItem> Query(List<ProbeItem> rows) => rows.AsQueryable();

	private static bool Throws<TException>(Action action)
		where TException : Exception
	{
		try
		{
			action();
			return false;
		}
		catch (TException)
		{
			return true;
		}
	}
}

internal enum ProbeRank
{
	Bronze = 0,
	Gold = 1
}

internal sealed record ProbeItem
{
	public int Id { get; init; }
	public string? Name { get; init; }
}

/// <summary>
/// Stand-in entity for the query and validation stages. A class, because
/// <see cref="DataQueryBuilder{TData}"/> constrains <c>TData</c> to reference types.
/// </summary>
internal sealed class ProbeRow
{
	public int Id { get; init; }
	public string? Name { get; init; }
}

/// <summary>
/// Compiled-query arguments whose <see cref="IDataQueryArgs"/> plumbing the source generator emits.
/// </summary>
[DataQueryArgs]
internal sealed partial record ProbeFilter(int MinId, string Name, int PageIndex, int PageSize);

/// <summary>Compiled-update arguments whose <see cref="IDataQueryArgs"/> plumbing the source generator emits.</summary>
[DataQueryArgs]
internal sealed partial record ProbeReprice(int Id, decimal Factor);

/// <summary>
/// Compiled-query arguments registered by hand rather than generated, so the gate covers that
/// entry point too.
/// </summary>
internal sealed record ProbeManualArgs(int Id, int Offset) : IDataQueryArgs
{
	public object?[] ReadSlots() => [Id, Offset];
}

[JsonSerializable(typeof(ProbeItem))]
internal sealed partial class ProbeJsonContext : JsonSerializerContext;

internal sealed record ProbeRequest : IRequest<string>;

internal sealed class ProbeHandler : IRequestHandler<ProbeRequest, string>
{
	public ValueTask<string> HandleAsync(ProbeRequest request, CancellationToken cancellationToken) =>
		ValueTask.FromResult("probe");
}

internal sealed record ProbeStreamRequest : IStreamRequest<int>;

internal sealed class ProbeStreamHandler : IStreamRequestHandler<ProbeStreamRequest, int>
{
	public async IAsyncEnumerable<int> HandleAsync(
		ProbeStreamRequest request,
		[System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		for (int i = 0; i < 3; i++)
		{
			await Task.Yield();
			yield return i;
		}
	}
}

internal sealed record ProbePagedRequest : IStreamPagedRequest<int>;

internal sealed class ProbePagedHandler : IStreamPagedRequestHandler<ProbePagedRequest, int>
{
	public IAsyncPagedEnumerable<int> HandleAsync(
		ProbePagedRequest request,
		CancellationToken cancellationToken = default) =>
		AsyncPagedEnumerable.Create(
			Source(cancellationToken),
			_ => ValueTask.FromResult(Pagination.FromTotalCount(3)));

	private static async IAsyncEnumerable<int> Source(
		[System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		for (int i = 0; i < 3; i++)
		{
			await Task.Yield();
			cancellationToken.ThrowIfCancellationRequested();
			yield return i;
		}
	}
}

internal sealed record ProbeEvent : System.Events.EventBase;

internal sealed record ProbeDeposited : System.Events.DomainEvents.DomainEvent
{
	public decimal Amount { get; init; }
}

internal sealed record ProbeShipped : System.Events.IntegrationEvents.IntegrationEvent
{
	public required string Reference { get; init; }
}

internal sealed class ProbeShippedLog
{
	public string? Received { get; set; }

	public int Count { get; set; }
}

internal sealed class ProbeShippedConsumer(ProbeShippedLog log) : System.Events.IEventConsumer<ProbeShipped>
{
	public Task ConsumeAsync(ProbeShipped @event, CancellationToken cancellationToken = default)
	{
		log.Received = @event.Reference;
		log.Count++;
		return Task.CompletedTask;
	}
}

[System.Events.EventName("Probe.Renamed", Version = 2)]
[System.Events.EventNameAlias("Probe.Renamed.Old")]
internal sealed record ProbeRenamed : System.Events.DomainEvents.DomainEvent
{
	public decimal Amount { get; init; }
}

/// <summary>Version 1 called the amount "Value".</summary>
internal sealed class ProbeRenamedFromVersionOne : System.Events.IEventUpcaster
{
	public string EventName => "Probe.Renamed";

	public int FromVersion => 1;

	public void Upcast(ref Utf8JsonReader source, Utf8JsonWriter target)
	{
		System.Text.Json.Nodes.JsonObject payload = System.Text.Json.Nodes.JsonNode.Parse(ref source)!.AsObject();
		if (payload.Remove("Value", out System.Text.Json.Nodes.JsonNode? value))
		{
			payload["Amount"] = value;
		}

		payload.WriteTo(target);
	}
}

[System.CacheType("Probe.Memento")]
internal sealed record ProbeMemento(int Count) : System.States.IMemento;

[JsonSerializable(typeof(ProbeDeposited))]
[JsonSerializable(typeof(ProbeShipped))]
[JsonSerializable(typeof(ProbeRenamed))]
[JsonSerializable(typeof(ProbeMemento))]
[JsonSerializable(typeof(System.Events.DomainEvents.EventPosition))]
internal sealed partial class ProbeEventsJsonContext : JsonSerializerContext;

internal sealed class ProbeStringRequest : IRestString
{
	public object GetStringContent() => new ProbeItem { Id = 1, Name = "first" };
}

internal sealed class ProbePatchRequest : IRestPatch
{
	public System.Collections.ObjectModel.Collection<IPatchOperation> PatchOperations { get; } = [];
}

[RestGet("/item")]
internal sealed partial class ProbeGetItemRequest : IRestRequestResult<ProbeItem>;

[RestGet("/items")]
internal sealed partial class ProbeStreamItemsRequest : IRestRequestStream<ProbeItem>;

[RestGet("/paged")]
internal sealed partial class ProbePagedItemsRequest : IRestRequestStreamPaged<ProbeItem>;

internal sealed class ProbeRestHandler : HttpMessageHandler
{
	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
		Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
		{
			Content = new StringContent(
				request.RequestUri!.AbsolutePath switch
				{
					var path when path.EndsWith("/items", StringComparison.Ordinal) => """[{"Id":1,"Name":"first"},{"Id":2,"Name":"second"}]""",
					var path when path.EndsWith("/paged", StringComparison.Ordinal) =>
						"""{"pagination":{"totalCount":2,"pageSize":2,"currentPage":1,"continuationToken":null},"items":[{"Id":1,"Name":"first"},{"Id":2,"Name":"second"}]}""",
					_ => """{"Id":1,"Name":"first"}"""
				},
				System.Text.Encoding.UTF8,
				"application/json"),
		});
}

[RestPost("/created", BodyFormat = RestSettings.BodyFormat.ByteArray)]
internal sealed partial class ProbeCreateRequest : IRestByteArray
{
	public ByteArrayContent GetByteArrayContent() => new([1, 2, 3]);
}

[RestGet("/download")]
internal sealed partial class ProbeDownloadRequest : IRestRequest;

internal sealed class ProbeTokenProvider : IRestTokenProvider
{
	public ValueTask<RestToken> GetTokenAsync(RestTokenContext context, CancellationToken cancellationToken) =>
		ValueTask.FromResult(new RestToken(context.Scheme, "probe-token", null));
}

/// <summary>Answers 503 to the first POST and 201 to the next, recording what every attempt carried; serves a 3-byte
/// download.</summary>
internal sealed class ProbeSecuredHandler : HttpMessageHandler
{
	public List<string?> Authorizations { get; } = [];

	public List<string?> Correlations { get; } = [];

	public List<string> IdempotencyKeys { get; } = [];

	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		if (request.RequestUri!.AbsolutePath.EndsWith("/download", StringComparison.Ordinal))
		{
			return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
			{
				Content = new ByteArrayContent([1, 2, 3]) { Headers = { ContentType = new("application/octet-stream") } },
			});
		}

		Authorizations.Add(request.Headers.Authorization?.ToString());
		Correlations.Add(request.Headers.TryGetValues("X-Correlation-Id", out IEnumerable<string>? correlation) ? correlation.Single() : null);
		IdempotencyKeys.Add(request.Headers.TryGetValues("Idempotency-Key", out IEnumerable<string>? keys) ? keys.Single() : string.Empty);
		return Task.FromResult(new HttpResponseMessage(IdempotencyKeys.Count == 1
			? System.Net.HttpStatusCode.ServiceUnavailable
			: System.Net.HttpStatusCode.Created));
	}
}

internal sealed class ProbeSerializerContext : IJsonSerializerContext
{
	public JsonSerializerOptions SerializerOptions => ProbeJsonContext.Default.Options;

	public JsonTypeInfo ResolveJsonTypeInfo(Type type) =>
		ProbeJsonContext.Default.GetTypeInfo(type)
		?? throw new InvalidOperationException($"No JsonTypeInfo registered for type '{type.FullName}'.");
}

// No validator on purpose: ProbeValidatorProvider supplies the one validator, which rejects the argument.
[ValidatorResolvedAtRuntime]
internal sealed record ProbeValidatedArgument : IRequiresValidation;

internal sealed record ProbeOrder : IRequiresValidation
{
	[Required] public string? Name { get; init; }
	[Range(1, 10)] public int Quantity { get; init; }
}

internal sealed record ProbeLine : IRequiresValidation
{
	[Required] public string? Sku { get; init; }
}

/// <summary>Replaces ProbeLine's attribute validator.</summary>
[ReplacesAttributeValidation]
internal sealed class ProbeLineRule : Validator<ProbeLine>
{
	public override IReadOnlyCollection<ValidationResult> Validate(ProbeLine instance) =>
		instance.Sku is null ? [new ValidationResult("line rule")] : [];
}

/// <summary>Runs once ProbeOrder's attributes pass; it rejects a quantity the attributes allow.</summary>
internal sealed class ProbeOrderRule : Validator<ProbeOrder>
{
	public override IReadOnlyCollection<ValidationResult> Validate(ProbeOrder instance) =>
		instance.Quantity == 7 ? [new ValidationResult("the rule rejects seven")] : [];
}

/// <summary>Runs even when ProbeOrder's attributes fail.</summary>
[RunsAfterFailedAttributes]
internal sealed class ProbeOrderAudit : Validator<ProbeOrder>
{
	public override IReadOnlyCollection<ValidationResult> Validate(ProbeOrder instance) =>
		instance.Name is null ? [new ValidationResult("audit")] : [];
}

/// <summary>Always finds the one validator of the ASP.NET Core stage, which rejects the argument.</summary>
internal sealed class ProbeValidatorProvider : IValidatorProvider
{
	private static readonly ProbeRejectingValidator s_validator = new();

	public IValidator? TryGetValidator(Type type) => s_validator;

	public IValidator? TryGetValidator<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.AllProperties)] TArgument>()
		where TArgument : class, IRequiresValidation => s_validator;
}

internal sealed class ProbeRejectingValidator : IValidator
{
	public int Order => 0;

	public IReadOnlyCollection<ValidationResult> Validate(object instance) => [new ValidationResult("Name is required.", ["Name"])];
}

internal sealed class ProbeEnvironment : IWebHostEnvironment
{
	public string WebRootPath { get; set; } = string.Empty;
	public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
	public string ApplicationName { get; set; } = "AotProbe";
	public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
	public string ContentRootPath { get; set; } = string.Empty;
	public string EnvironmentName { get; set; } = "Production";
}

internal sealed class ProbeCalls
{
	private int _quotes;
	private int _charges;

	public int Quotes => _quotes;

	public int Charges => _charges;

	public void Quote() => Interlocked.Increment(ref _quotes);

	public void Charge() => Interlocked.Increment(ref _charges);
}

/// <summary>An authenticated principal without roles; counts its reads, which only the authorization behaviors make.</summary>
internal sealed class ProbePrincipalAccessor : IPipelinePrincipalAccessor
{
	private static readonly ClaimsPrincipal s_principal = new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "probe")], "probe"));
	private int _reads;

	public int Reads => _reads;

	public ClaimsPrincipal? Principal
	{
		get
		{
			Interlocked.Increment(ref _reads);
			return s_principal;
		}
	}
}

/// <summary>An authorized, cacheable request with an <see cref="int"/> response; 0 makes the handler fail.</summary>
internal sealed record ProbeQuoteRequest(int Id) : IRequest<int>, IAuthorizedRequest, ICacheableRequest
{
	public string CacheKey => Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

internal sealed class ProbeQuoteHandler(ProbeCalls calls) : IRequestHandler<ProbeQuoteRequest, int>
{
	public ValueTask<int> HandleAsync(ProbeQuoteRequest request, CancellationToken cancellationToken = default)
	{
		calls.Quote();
		return request.Id == 0 ? throw new InvalidOperationException("no quote") : ValueTask.FromResult(request.Id * 2);
	}
}

internal sealed class ProbeQuoteRecovery : IRequestHandlerException<ProbeQuoteRequest, int>
{
	public ValueTask<int> HandleAsync(ProbeQuoteRequest request, Exception exception, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult(-1);
}

/// <summary>Requires a role the probe's principal lacks.</summary>
internal sealed record ProbeAdminRequest : IRequest<int>, IAuthorizedRequest
{
	public IReadOnlyCollection<string> RequiredRoles => ["admin"];
}

internal sealed class ProbeAdminHandler : IRequestHandler<ProbeAdminRequest, int>
{
	public ValueTask<int> HandleAsync(ProbeAdminRequest request, CancellationToken cancellationToken = default) => ValueTask.FromResult(1);
}

/// <summary>Streams 1, 2, 3; failing, it throws after 2.</summary>
internal sealed record ProbeCountRequest(bool Fail) : IStreamRequest<int>, IAuthorizedRequest;

internal sealed class ProbeCountHandler : IStreamRequestHandler<ProbeCountRequest, int>
{
	public IAsyncEnumerable<int> HandleAsync(ProbeCountRequest request, CancellationToken cancellationToken = default) =>
		Count(request.Fail, cancellationToken);

	internal static async IAsyncEnumerable<int> Count(bool fail, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
	{
		for (int value = 1; value <= 3; value++)
		{
			await Task.Yield();
			cancellationToken.ThrowIfCancellationRequested();
			if (fail && value == 3)
			{
				throw new InvalidOperationException("no third item");
			}

			yield return value;
		}
	}
}

internal sealed class ProbeCountRecovery : IRequestHandlerException<ProbeCountRequest, int>
{
	public ValueTask<int> HandleAsync(ProbeCountRequest request, Exception exception, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult(-1);
}

/// <summary>Pages 1, 2, 3 (three in total); failing, the handler throws before any page.</summary>
internal sealed record ProbeCountPagedRequest(bool Fail) : IStreamPagedRequest<int>, IAuthorizedRequest;

internal sealed class ProbeCountPagedHandler : IStreamPagedRequestHandler<ProbeCountPagedRequest, int>
{
	public IAsyncPagedEnumerable<int> HandleAsync(ProbeCountPagedRequest request, CancellationToken cancellationToken = default) =>
		request.Fail
			? throw new InvalidOperationException("no page")
			: ProbeCountHandler.Count(fail: false, cancellationToken).ToAsyncPagedEnumerable(3);
}

internal sealed class ProbeCountPagedRecovery : IRequestHandlerException<ProbeCountPagedRequest, int>
{
	public ValueTask<int> HandleAsync(ProbeCountPagedRequest request, Exception exception, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult(-1);
}

/// <summary>An idempotent command whose stored response is a <see cref="Result{TValue}"/> of
/// <see cref="int"/>.</summary>
internal sealed record ProbeChargeRequest(int Amount)
	: IRequest<Result<int>>, IIdempotentRequest, IRequiresDataUnitOfWork
{
	public string IdempotencyKey { get; init; } = "";
}

internal sealed class ProbeChargeHandler(ProbeCalls calls) : IRequestHandler<ProbeChargeRequest, Result<int>>
{
	public ValueTask<Result<int>> HandleAsync(ProbeChargeRequest request, CancellationToken cancellationToken = default)
	{
		calls.Charge();
		return ValueTask.FromResult(Result.Created(request.Amount * 2));
	}
}

/// <summary>A clock the probe moves forward.</summary>
internal sealed class ProbeClock(DateTimeOffset start) : TimeProvider
{
	private DateTimeOffset _now = start;

	public override DateTimeOffset GetUtcNow() => _now;

	public void Advance(TimeSpan by) => _now += by;
}

[JsonSerializable(typeof(Result<int>))]
internal sealed partial class ProbeIdempotencyJsonContext : JsonSerializerContext;

/// <summary>A data record with an optimistic concurrency version.</summary>
[DataRecord]
[Table("ProbeDocs")]
internal sealed class ProbeDoc
{
	[Key]
	public int Id { get; set; }

	public string Title { get; set; } = string.Empty;

	[ConcurrencyCheck]
	public int Version { get; set; }
}

internal sealed record ProbeDocView(int Id, string Title);

[DataRecord]
[Table("ProbeProducts")]
internal sealed class ProbeProduct
{
	[Key]
	public int Id { get; set; }

	public decimal Price { get; set; }
}
