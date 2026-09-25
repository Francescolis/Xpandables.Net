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
using System.Events;
using System.Events.Data;
using System.Events.Data.Scripts;
using System.Handlers;
using System.Net;
using System.Optionals;
using System.Rests;
using System.Rests.RequestBuilders;
using System.IO.Pipelines;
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
			await StageAsync("cursor", () => { ExerciseCursor(); return Task.CompletedTask; }).ConfigureAwait(false);
			await StageAsync("data", () => { ExerciseData(); return Task.CompletedTask; }).ConfigureAwait(false);
			await StageAsync("rests", ExerciseRestsAsync).ConfigureAwait(false);
			await StageAsync("optional-json", () => { ExerciseOptionalJson(); return Task.CompletedTask; }).ConfigureAwait(false);
			await StageAsync("validations", () => { ExerciseValidations(); return Task.CompletedTask; }).ConfigureAwait(false);
			await StageAsync("data-predicates", () => { ExerciseDataPredicates(); return Task.CompletedTask; }).ConfigureAwait(false);
			await StageAsync("data-compiled", () => { ExerciseCompiledQueries(); return Task.CompletedTask; }).ConfigureAwait(false);
			await StageAsync("data-sqlite", ExerciseDataSqliteAsync).ConfigureAwait(false);
			await StageAsync("data-leases", ExerciseDataLeasesAsync).ConfigureAwait(false);
			await StageAsync("data-joins", ExerciseDataJoinsAsync).ConfigureAwait(false);
			await StageAsync("events-sqlite", ExerciseEventsSqliteAsync).ConfigureAwait(false);
			await StageAsync("rests-client", ExerciseRestClientAsync).ConfigureAwait(false);
			await StageAsync("aspnetcore", ExerciseAspNetCoreAsync).ConfigureAwait(false);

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

		string response = await mediator.SendAsync<ProbeRequest, string>(new ProbeRequest()).ConfigureAwait(false);
		Require(response == "probe", "mediator typed dispatch");

		int streamed = 0;
		await foreach (int _ in mediator.CreateStreamAsync<ProbeStreamRequest, int>(new ProbeStreamRequest())
			.ConfigureAwait(false))
		{
			streamed++;
		}

		Require(streamed == 3, "mediator stream dispatch");

		IAsyncPagedEnumerable<int> paged = mediator.CreateStreamPagedAsync<ProbePagedRequest, int>(new ProbePagedRequest());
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
		Require(projectedPagination.TotalCount == 3, "paged linq pagination flow");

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

		static async IAsyncEnumerable<ProbeItem> Source()
		{
			await Task.Yield();
			yield return new ProbeItem { Id = 1, Name = "first" };
			yield return new ProbeItem { Id = 2, Name = "second" };
		}
	}

	private static void ExerciseCursor()
	{
		// The cursor path is the deepest AOT hazard in the solution: token formatting and parsing used
		// to run through a reflection conversion engine (MakeGenericType, Activator.CreateInstance,
		// TypeDescriptor, reflection-based JsonSerializer) behind unconditional IL2026/IL3050
		// suppressions.
		CursorOptions<ProbeItem> byId = CursorOptions.For<ProbeItem>()
			.WithKey<int>(item => item.Id)
			.Forward()
			.Build();

		Require(byId.ParseToken(byId.FormatToken(42)) is int and 42, "int cursor round trip");

		CursorOptions<ProbeItem> byName = CursorOptions.Create<ProbeItem, string>(item => item.Name!);
		Require((string?)byName.ParseToken(byName.FormatToken("abc")) == "abc", "string cursor round trip");

		// Each closed CursorTokenConverter<T> builds its parser from a switch over the statically known
		// type argument. A published binary is where a reflective fallback would have surfaced, so the
		// non-trivial scalars are exercised here rather than only in the unit tests.
		Guid guid = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
		CursorOptions<ProbeItem> byGuid = CursorOptions.Create<ProbeItem, Guid>(_ => Guid.Empty);
		Require(byGuid.ParseToken(byGuid.FormatToken(guid)) is Guid parsedGuid && parsedGuid == guid, "guid cursor");

		CursorOptions<ProbeItem> byRank = CursorOptions.Create<ProbeItem, ProbeRank>(_ => ProbeRank.Bronze);
		Require(byRank.ParseToken(byRank.FormatToken(ProbeRank.Gold)) is ProbeRank.Gold, "enum cursor");

		DateTimeOffset stamp = new(2026, 8, 9, 13, 45, 30, TimeSpan.Zero);
		CursorOptions<ProbeItem> byStamp = CursorOptions.Create<ProbeItem, DateTimeOffset>(_ => DateTimeOffset.MinValue);
		Require(byStamp.ParseToken(byStamp.FormatToken(stamp)) is DateTimeOffset back && back == stamp, "date cursor");

		CursorOptions<ProbeItem> byOptionalId = CursorOptions.Create<ProbeItem, int?>(item => item.Id);
		Require(byOptionalId.ParseToken(null) is null, "nullable cursor null token");
		Require(byOptionalId.ParseToken("7") is int and 7, "nullable cursor value token");
	}

	private static void ExerciseData()
	{
		// Scalar mapping is the part of DataSqlMapper that is now reflection-free. Exercising it here is
		// what makes its fix verifiable: the trimmer removes what the probe never calls, so an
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
	/// Only the single-parameter <c>Where</c>/<c>OrWhere</c>/<c>WhereNot</c> overloads are used. The
	/// joined-entity overloads build a delegate type at run time and are annotated
	/// <c>RequiresDynamicCode</c> accordingly; calling them here would emit the warning they already
	/// declare and bury any genuine finding. Translation to SQL is likewise left out — the builders are
	/// annotated at type level.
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
	/// the type; the gate confirms the trimmer keeps what the registrations reach. SQL translation is
	/// left out for the reason given on the previous stage.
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
	/// This is the exercise that gives the factory's fix meaning. Constructing a converter for
	/// <c>Optional&lt;T&gt;</c> used to go through <c>MakeGenericType</c> behind an unconditional IL3050
	/// suppression, which is safe for reference types — they share one canonical instantiation — but
	/// throws under AOT for a value type that was never statically reachable. Value types are therefore
	/// the whole point of this stage; a reference-type-only exercise would pass either way.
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
		_ = services.AddXCompositeValidator();
		// ValidatorProvider takes IValidatorFactory, so the factory has to be registered alongside it.
		_ = services.AddXValidatorFactory();
		_ = services.AddXValidatorProvider();

		using ServiceProvider provider = services.BuildServiceProvider();
		Require(provider.GetService<IValidatorProvider>() is not null, "validator provider resolved");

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
		Require(options.MaxLoggedBodyLength > 0, "rest client options defaults");

		// Both composers previously reached reflection-based serialization behind unconditional
		// IL2026/IL3050 suppressions, so this is the exercise that makes their fix meaningful.
		RestRequestContext stringContext = new()
		{
			Request = new ProbeStringRequest(),
			Attribute = new RestPostAttribute("/probe")
			{
				Location = RestSettings.Location.Body,
				BodyFormat = RestSettings.BodyFormat.String
			},
			Message = new HttpRequestMessage(),
			IsAborted = false
		};

		await new RestStringComposer(new ProbeSerializerContext())
			.ComposeAsync(stringContext).ConfigureAwait(false);

		string stringBody = await stringContext.Message.Content!.ReadAsStringAsync().ConfigureAwait(false);
		Require(stringBody.Contains("first", StringComparison.Ordinal), "rest string body");

		var patchRequest = new ProbePatchRequest();
		patchRequest.PatchOperations.Add(new PatchOperation("replace", "/name") { Value = "probe" });

		RestRequestContext patchContext = new()
		{
			Request = patchRequest,
			Attribute = new RestPatchAttribute("/probe"),
			Message = new HttpRequestMessage(),
			IsAborted = false
		};

		await new RestPatchComposer().ComposeAsync(patchContext).ConfigureAwait(false);

		string patchBody = await patchContext.Message.Content!.ReadAsStringAsync().ConfigureAwait(false);
		Require(patchBody.Contains("\"op\":\"replace\"", StringComparison.Ordinal), "rest patch body");
	}

	/// <summary>
	/// Runs SQL against a real SQLite database: the SQL builder translates inserts, a batch insert, a compiled
	/// query and a count, the connection scope binds their parameters, and the mapper reads scalars back.
	/// </summary>
	/// <remarks>
	/// Materialising entities (<c>DataRepository</c>, <c>DataUnitOfWork</c>, <c>DataSqlMapper.MapToEntity</c>)
	/// is left out: it reads the entity type reflectively and is annotated <c>RequiresUnreferencedCode</c> until
	/// the entity generator replaces it. Everything this stage calls is annotation-free.
	/// </remarks>
	private static async Task ExerciseDataSqliteAsync()
	{
		IDataConnectionScope scope = await OpenSqliteScopeAsync().ConfigureAwait(false);
		await using (scope.ConfigureAwait(false))
		{
			await ExecuteAsync(scope, "CREATE TABLE \"ProbeRow\" (\"Id\" INTEGER NOT NULL PRIMARY KEY, \"Name\" TEXT NULL)").ConfigureAwait(false);

			LiteDataSqlBuilder builder = new();
			await ExecuteAsync(scope, builder.BuildInsert(new ProbeRow { Id = 1, Name = "one" })).ConfigureAwait(false);
			await ExecuteAsync(scope, builder.BuildInsertBatch<ProbeRow>(
				[new ProbeRow { Id = 2, Name = "two" }, new ProbeRow { Id = 3, Name = "three" }])).ConfigureAwait(false);

			CompiledDataQuery<ProbeRow, int, int, string?> names =
				DataQuery.Compile<ProbeRow, int, int, string?>(args =>
					DataQuery.For<ProbeRow>().Where(row => row.Id > args.Value1).OrderBy(row => row.Id).Take(args.Value2).Select(row => row.Name));

			// The bound query fills in its arguments; the builder alone would translate the template with placeholders.
			List<string?> read = await ReadScalarsAsync<string?>(scope, names.Bind(1, 5).BuildSelect(builder)).ConfigureAwait(false);
			Require(read.Count == 2 && read[0] == "two" && read[1] == "three", "sqlite compiled query");

			List<long> count = await ReadScalarsAsync<long>(
				scope,
				builder.BuildCount(DataQuery.For<ProbeRow>().Where(row => row.Name != null).Build())).ConfigureAwait(false);
			Require(count.Count == 1 && count[0] == 3, "sqlite count");
		}
	}

	/// <summary>
	/// Leases connections from the provider's data source: on a SQLite database file, a scope from the scope factory
	/// runs a transaction on one pinned connection — refusing an overlapping lease — and concurrent counts outside
	/// it, each on a connection of its own.
	/// </summary>
	private static async Task ExerciseDataLeasesAsync()
	{
		string path = Path.Combine(Path.GetTempPath(), $"xp-aotprobe-{Guid.NewGuid():N}.db");
		DbProviderFactories.RegisterFactory("Microsoft.Data.Sqlite", SqliteFactory.Instance);

		try
		{
			DataConnectionFactory factory = new("Microsoft.Data.Sqlite", $"Data Source={path};Pooling=False", SqlDialect.SQLite);
			await using (factory.ConfigureAwait(false))
			{
				LiteDataSqlBuilder builder = new();
				IDataConnectionScope scope = new DataConnectionScopeFactory(factory).CreateScope();
				await using (scope.ConfigureAwait(false))
				{
					await ExecuteLeasedAsync(scope, new SqlQueryResult("CREATE TABLE \"ProbeRow\" (\"Id\" INTEGER NOT NULL PRIMARY KEY, \"Name\" TEXT NULL)", [])).ConfigureAwait(false);

					IDataTransaction transaction = await scope.BeginTransactionAsync().ConfigureAwait(false);
					await using (transaction.ConfigureAwait(false))
					{
						DataConnectionLease lease = await scope.LeaseAsync().ConfigureAwait(false);
						await using (lease.ConfigureAwait(false))
						{
							Require(lease.IsPinned && lease.Transaction == transaction.DbTransaction, "lease in a transaction");

							using DbCommand insert = lease.CreateCommand(builder.BuildInsert(new ProbeRow { Id = 1, Name = "one" }));
							_ = await insert.ExecuteNonQueryAsync().ConfigureAwait(false);

							bool refused = false;
							try
							{
								_ = await scope.LeaseAsync().ConfigureAwait(false);
							}
							catch (InvalidOperationException)
							{
								refused = true;
							}

							Require(refused, "overlapping lease in a transaction");
						}

						await transaction.CommitAsync().ConfigureAwait(false);
					}

					SqlQueryResult count = builder.BuildCount(DataQuery.For<ProbeRow>().Where(row => row.Name != null).Build());
					long[] counts = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => CountLeasedAsync(scope, count))).ConfigureAwait(false);
					Require(Array.TrueForAll(counts, value => value == 1), "concurrent leases");
				}
			}
		}
		finally
		{
			SqliteConnection.ClearAllPools();
			try
			{
				File.Delete(path);
			}
			catch (IOException)
			{
				// A temporary file; the test run does not depend on its removal.
			}
		}
	}

	/// <summary>
	/// Filters over a joined row as the outbox claim does — a left self-join and a predicate on the joined side,
	/// combined with one on the base row — and runs it on SQLite. Predicates over two different joined entities
	/// cannot be combined without dynamic code: that must throw <see cref="NotSupportedException"/> naming the
	/// one-lambda form.
	/// </summary>
	private static async Task ExerciseDataJoinsAsync()
	{
		IDataConnectionScope scope = await OpenSqliteScopeAsync().ConfigureAwait(false);
		await using (scope.ConfigureAwait(false))
		{
			await ExecuteAsync(scope, "CREATE TABLE \"ProbeRow\" (\"Id\" INTEGER NOT NULL PRIMARY KEY, \"Name\" TEXT NULL)").ConfigureAwait(false);
			await ExecuteAsync(scope, "INSERT INTO \"ProbeRow\" VALUES (1, 'a'), (2, 'b'), (3, NULL)").ConfigureAwait(false);

			LiteDataSqlBuilder builder = new();

			// Rows without a later row of the same name: the shape of "not queued behind an earlier event of its key".
			DataQuery<ProbeRow, int> query = DataQuery.For<ProbeRow>()
				.LeftJoin<ProbeRow>((row, later) => row.Name == later.Name && later.Id > row.Id, "later")
				.Where(row => row.Id > 0)
				.Where<ProbeRow>((row, later) => later.Name == null)
				.OrderBy(row => row.Id)
				.Select(row => row.Id);

			List<long> ids = await ReadScalarsAsync<long>(scope, builder.BuildSelect(query)).ConfigureAwait(false);
			Require(ids.Count == 3 && ids[0] == 1 && ids[2] == 3, "joined predicate");

			bool refused = false;
			try
			{
				_ = DataQuery.For<ProbeRow>()
					.InnerJoin<ProbeFilterRow>((row, filter) => row.Id == filter.RowId)
					.InnerJoin<ProbeTagRow>((row, tag) => row.Id == tag.RowId)
					.Where<ProbeFilterRow>((row, filter) => filter.RowId > 0)
					.Where<ProbeTagRow>((row, tag) => tag.RowId > 0);
			}
			catch (NotSupportedException exception) when (exception.Message.Contains("Where<ProbeFilterRow, ProbeTagRow>", StringComparison.Ordinal))
			{
				refused = true;
			}

			Require(refused, "predicates over different joins without dynamic code");
		}
	}

	private static async Task ExecuteLeasedAsync(IDataConnectionScope scope, SqlQueryResult statement)
	{
		DataConnectionLease lease = await scope.LeaseAsync().ConfigureAwait(false);
		await using (lease.ConfigureAwait(false))
		{
			using DbCommand command = lease.CreateCommand(statement);
			_ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
		}
	}

	private static async Task<long> CountLeasedAsync(IDataConnectionScope scope, SqlQueryResult count)
	{
		DataConnectionLease lease = await scope.LeaseAsync().ConfigureAwait(false);
		await using (lease.ConfigureAwait(false))
		{
			using DbCommand command = lease.CreateCommand(count);
			return Convert.ToInt64(await command.ExecuteScalarAsync().ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
		}
	}

	/// <summary>
	/// Creates the event tables from the shipped SQLite script, then writes and reads an outbox row through
	/// the SQL builder: the event entities' table and column mappings meet the real schema.
	/// </summary>
	/// <remarks>
	/// The event stores themselves read through <c>DataRepository</c>, which is annotated
	/// <c>RequiresUnreferencedCode</c> until the entity generator lands; this stage covers the schema and the
	/// entity mapping they rely on.
	/// </remarks>
	private static async Task ExerciseEventsSqliteAsync()
	{
		IDataConnectionScope scope = await OpenSqliteScopeAsync().ConfigureAwait(false);
		await using (scope.ConfigureAwait(false))
		{
			await ExecuteAsync(scope, new SqliteEventTableScripts().GetCreateAllTablesScript()).ConfigureAwait(false);

			LiteDataSqlBuilder builder = new();
			var keyId = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
			await ExecuteAsync(scope, builder.BuildInsert(new DataEventOutbox
			{
				KeyId = keyId,
				EventName = "ProbeEvent",
				EventData = "{}",
				Status = nameof(EventStatus.PENDING),
				OrderingKey = "probe"
			})).ConfigureAwait(false);

			List<string> pending = await ReadScalarsAsync<string>(
				scope,
				builder.BuildSelect(DataQuery.For<DataEventOutbox>()
					.Where(e => e.Status == nameof(EventStatus.PENDING) && e.OrderingKey == "probe")
					.Select(e => e.EventName))).ConfigureAwait(false);
			Require(pending.Count == 1 && pending[0] == "ProbeEvent", "outbox row through the event schema");

			List<Guid> keys = await ReadScalarsAsync<Guid>(
				scope,
				builder.BuildSelect(DataQuery.For<DataEventOutbox>().Select(e => e.KeyId))).ConfigureAwait(false);
			Require(keys.Count == 1 && keys[0] == keyId, "outbox key read back");
		}
	}

	/// <summary>
	/// Sends a real request through <see cref="IRestClient"/>: request composition, the HTTP client pipeline
	/// (an in-memory handler), and response composition with source-generated JSON metadata.
	/// </summary>
	private static async Task ExerciseRestClientAsync()
	{
		ServiceCollection services = new();
		services.AddSingleton(new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = ProbeJsonContext.Default });
		services.AddXJsonSerializerContext();
		services.AddXRestAttributeProvider();
		services.AddXRestRequestComposers();
		services.AddXRestResponseComposers();
		services.AddXRestClient((_, client) => client.BaseAddress = new Uri("https://probe.test/"))
			.ConfigurePrimaryHttpMessageHandler(static () => new ProbeHttpHandler());

		await using ServiceProvider provider = services.BuildServiceProvider();
		AsyncServiceScope scope = provider.CreateAsyncScope();
		await using (scope.ConfigureAwait(false))
		{
			IRestClient client = scope.ServiceProvider.GetRequiredService<IRestClient>();

			using RestResponse response = await client.SendAsync(new ProbeGetItemRequest()).ConfigureAwait(false);
			Require(response.Result.IsSuccess, "rest send status");
			Require(response.Result.TryGetValue(out ProbeItem? item) && item?.Name == "rest", "rest response body");

			using RestResponse posted = await client.SendAsync(new ProbePostItemRequest()).ConfigureAwait(false);
			Require(posted.Result.StatusCode == HttpStatusCode.Created, "rest post status");
		}
	}

	/// <summary>
	/// Runs the ASP.NET Core integration on a <see cref="DefaultHttpContext"/>: the result middleware turns an
	/// exception into a problem response, and the endpoint validator short-circuits an invalid argument.
	/// </summary>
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
		Require(failing.Response.StatusCode == StatusCodes.Status404NotFound, "result middleware status");
		Require((await ReadBodyAsync(failing).ConfigureAwait(false)).Contains("404", StringComparison.Ordinal), "result middleware problem body");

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
	/// A scope over a private in-memory SQLite database. The provider is registered by instance: registering it
	/// by type is annotated <c>RequiresUnreferencedCode</c>.
	/// </summary>
	private static async Task<IDataConnectionScope> OpenSqliteScopeAsync()
	{
		DbProviderFactories.RegisterFactory("Microsoft.Data.Sqlite", SqliteFactory.Instance);

		DataConnectionScopeFactory scopes = new(
			new DataConnectionFactory("Microsoft.Data.Sqlite", "Data Source=:memory:", SqlDialect.SQLite));

		return await scopes.CreateOpenScopeAsync().ConfigureAwait(false);
	}

	private static async Task ExecuteAsync(IDataConnectionScope scope, string sql)
	{
		using DbCommand command = scope.CreateCommand();
		command.CommandText = sql;
		_ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
	}

	private static async Task ExecuteAsync(IDataConnectionScope scope, SqlQueryResult query)
	{
		using DbCommand command = scope.CreateCommand(query);
		_ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
	}

	private static async Task<List<T>> ReadScalarsAsync<T>(IDataConnectionScope scope, SqlQueryResult query)
	{
		DataSqlMapper mapper = new();
		List<T> values = [];

		using DbCommand command = scope.CreateCommand(query);
		using DbDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
		while (await reader.ReadAsync().ConfigureAwait(false))
		{
			values.Add(mapper.MapToScalar<T>(reader));
		}

		return values;
	}

	private static void Require(bool condition, string what)
	{
		if (!condition)
		{
			throw new InvalidOperationException($"AOT probe check failed: {what}.");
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

/// <summary>Stand-in entities joined to <see cref="ProbeRow"/> by the joins stage.</summary>
internal sealed class ProbeFilterRow
{
	public int RowId { get; init; }
}

/// <inheritdoc cref="ProbeFilterRow"/>
internal sealed class ProbeTagRow
{
	public int RowId { get; init; }
}

/// <summary>
/// Compiled-query arguments whose <see cref="IDataQueryArgs"/> plumbing the source generator emits.
/// </summary>
[DataQueryArgs]
internal sealed partial record ProbeFilter(int MinId, string Name, int PageIndex, int PageSize);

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

[RestGet("/items/1")]
internal sealed record ProbeGetItemRequest : IRestRequestResult<ProbeItem>;

[RestPost("/items")]
internal sealed record ProbePostItemRequest : IRestRequest;

/// <summary>Answers the rest-client stage without a network: a JSON item for a GET, 201 for a POST.</summary>
internal sealed class ProbeHttpHandler : HttpMessageHandler
{
	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
		Task.FromResult(request.Method == HttpMethod.Get
			? new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new StringContent("""{"id":1,"name":"rest"}""", Encoding.UTF8, "application/json")
			}
			: new HttpResponseMessage(HttpStatusCode.Created));
}

internal sealed record ProbeValidatedArgument : IRequiresValidation;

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

internal sealed class ProbeStringRequest : IRestString
{
	public object GetStringContent() => new ProbeItem { Id = 1, Name = "first" };
}

internal sealed class ProbePatchRequest : IRestPatch
{
	public System.Collections.ObjectModel.Collection<IPatchOperation> PatchOperations { get; } = [];
}

internal sealed class ProbeSerializerContext : IJsonSerializerContext
{
	public JsonSerializerOptions SerializerOptions => ProbeJsonContext.Default.Options;

	public JsonTypeInfo ResolveJsonTypeInfo(Type type) =>
		ProbeJsonContext.Default.GetTypeInfo(type)
		?? throw new InvalidOperationException($"No JsonTypeInfo registered for type '{type.FullName}'.");
}
