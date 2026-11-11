using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Data.Common;
using System.Handlers;
using System.Handlers.Generated;
using System.Net;
using System.Net.Http.Json;
using System.Results;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

// A minimal API application published Native AOT. Each request below is answered by the published binary itself;
// the process exits with 0 only when every answer is the expected one.
WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:5199");
builder.Logging.ClearProviders();

builder.Services
	.AddXJsonSerializerOptions(options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, ProbeJsonContext.Default))
	.AddXResultMiddleware()
	.AddXResultProblemDetails()
	.AddXResultEndpointValidator()
	.AddXAsyncPaged()
	.AddXAotProbeWebValidators()
	.AddSingleton<Greeter>()
	.AddSingleton<CommitLog>()
	.AddSingleton<PaymentLog>()
	.AddSingleton<IIdempotencyStore, ProbeIdempotencyStore>()
	.AddSingleton<IExceptionStatusMapper, ProbeStatusMapper>()
	.AddScoped<IDataUnitOfWork, ProbeUnitOfWork>()
	.AddXMediator()
	.AddXAotProbeWebHandlers()
	.AddXMinimalEndpointRoutesGenerated();

WebApplication app = builder.Build();
app.UseXResultMiddleware();
app.UseXMinimalEndpointRoutes();
await app.StartAsync().ConfigureAwait(false);

List<string> failures = [];
using HttpClient http = new() { BaseAddress = new Uri("http://127.0.0.1:5199") };

// A constructor-injected route; a string value is text, not JSON.
using (HttpResponseMessage hello = await http.GetAsync(new Uri("/hello/ada", UriKind.Relative)).ConfigureAwait(false))
{
	string body = await hello.Content.ReadAsStringAsync().ConfigureAwait(false);
	Expect(hello, HttpStatusCode.OK, "text/plain", "hello");
	Check(body == "hello ada", $"hello body '{body}'");
}

// Endpoint validation: 400 problem details; a valid order is created as JSON.
using (HttpResponseMessage invalid = await http.PostAsJsonAsync("/orders", new Order(""), ProbeJsonContext.Default.Order).ConfigureAwait(false))
{
	Expect(invalid, HttpStatusCode.BadRequest, "application/problem+json", "invalid order");
}

using (HttpResponseMessage created = await http.PostAsJsonAsync("/orders", new Order("Ada"), ProbeJsonContext.Default.Order).ConfigureAwait(false))
{
	Expect(created, HttpStatusCode.Created, "application/json", "created order");
	Order? order = await created.Content.ReadFromJsonAsync(ProbeJsonContext.Default.Order).ConfigureAwait(false);
	Check(order?.Name == "Ada", "created order body");
}

// A type validated by its attributes only, through the generated validator.
using (HttpResponseMessage badSignup = await http.PostAsJsonAsync("/signups", new Signup { Email = "nope" }, ProbeJsonContext.Default.Signup).ConfigureAwait(false))
{
	Expect(badSignup, HttpStatusCode.BadRequest, "application/problem+json", "invalid signup");
	string badSignupBody = await badSignup.Content.ReadAsStringAsync().ConfigureAwait(false);
	Check(badSignupBody.Contains("\"email\":[", StringComparison.Ordinal), "signup error keyed by its camelCase key");
	Check(badSignupBody.Contains("\"nick_name\":[", StringComparison.Ordinal), "signup error keyed by its JsonPropertyName");
}

using (HttpResponseMessage signup = await http.PostAsJsonAsync("/signups", new Signup { Email = "ada@example.org", Nick = "ada" }, ProbeJsonContext.Default.Signup).ConfigureAwait(false))
{
	Expect(signup, HttpStatusCode.Created, "application/json", "signup");
}

using (HttpResponseMessage missing = await http.GetAsync(new Uri("/missing/42", UriKind.Relative)).ConfigureAwait(false))
{
	Expect(missing, HttpStatusCode.NotFound, "application/problem+json", "missing");
}

// The application's exception mapping, consulted first.
using (HttpResponseMessage file = await http.GetAsync(new Uri("/files/report.pdf", UriKind.Relative)).ConfigureAwait(false))
{
	Expect(file, HttpStatusCode.NotFound, "application/problem+json", "mapped exception");
}

// A redirect: its status and Location, no body.
using (HttpClient noRedirect = new(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri("http://127.0.0.1:5199") })
using (HttpResponseMessage moved = await noRedirect.GetAsync(new Uri("/moved", UriKind.Relative)).ConfigureAwait(false))
{
	Check(moved.StatusCode == HttpStatusCode.Found, $"moved status {(int)moved.StatusCode}");
	Check(moved.Headers.Location?.OriginalString == "/hello/ada", $"moved location '{moved.Headers.Location}'");
	Check((await moved.Content.ReadAsByteArrayAsync().ConfigureAwait(false)).Length == 0, "moved body is empty");
}

// The mediator pipeline: validation and unit of work closed by the generated handler registration, for a request
// with a response and for one without.
using (HttpResponseMessage quote = await http.GetAsync(new Uri("/quote/7", UriKind.Relative)).ConfigureAwait(false))
{
	Expect(quote, HttpStatusCode.OK, "application/json", "quote");
	Check(await quote.Content.ReadAsStringAsync().ConfigureAwait(false) == "42", "quote body");
}

using (HttpResponseMessage rejected = await http.GetAsync(new Uri("/quote/0", UriKind.Relative)).ConfigureAwait(false))
{
	Expect(rejected, HttpStatusCode.BadRequest, "application/problem+json", "rejected quote");
}

using (HttpResponseMessage shipped = await http.PostAsync(new Uri("/ship/ada", UriKind.Relative), content: null).ConfigureAwait(false))
{
	Check(shipped.StatusCode == HttpStatusCode.OK, $"ship status {shipped.StatusCode}");
}

CommitLog log = app.Services.GetRequiredService<CommitLog>();
Check(log.Commits == 2, $"commits {log.Commits} (a quote and a shipment; the rejected quote never reaches the unit of work)");

// Idempotency: the Idempotency-Key header reaches the command through the generated setter, the second request with
// the key replays the stored response without running the handler, a request without the header is 400.
string[] payments = new string[2];
for (int attempt = 0; attempt < payments.Length; attempt++)
{
	using HttpRequestMessage pay = new(HttpMethod.Post, new Uri("/payments", UriKind.Relative))
	{
		Content = JsonContent.Create(new Payment(7), ProbeJsonContext.Default.Payment),
	};
	pay.Headers.Add("Idempotency-Key", "pay-1");
	using HttpResponseMessage paid = await http.SendAsync(pay).ConfigureAwait(false);
	Check(paid.StatusCode == HttpStatusCode.OK, $"payment {attempt}: {(int)paid.StatusCode}");
	payments[attempt] = await paid.Content.ReadAsStringAsync().ConfigureAwait(false);
}

Check(payments[0] == "payment 1" && payments[1] == "payment 1", $"payment replay '{payments[0]}' / '{payments[1]}'");

using (HttpResponseMessage unkeyed = await http
	.PostAsJsonAsync("/payments", new Payment(7), ProbeJsonContext.Default.Payment)
	.ConfigureAwait(false))
{
	Expect(unkeyed, HttpStatusCode.BadRequest, "application/problem+json", "payment without Idempotency-Key");
}

PaymentLog paymentLog = app.Services.GetRequiredService<PaymentLog>();
Check(paymentLog.Payments == 1, $"payments {paymentLog.Payments} (the replay and the unkeyed request run no handler)");
Check(
	log.Commits == 5,
	$"commits {log.Commits} (the first payment commits its idempotency transaction and its unit of work; the replay "
	+ "commits its read)");

// A paged stream (Xpandables.AspNetCore.AsyncPaged), serialized with the source-generated metadata.
using (HttpResponseMessage paged = await http.GetAsync(new Uri("/paged-orders", UriKind.Relative)).ConfigureAwait(false))
{
	string body = await paged.Content.ReadAsStringAsync().ConfigureAwait(false);
	Expect(paged, HttpStatusCode.OK, "application/json", "paged orders");
	Check(body.Contains("\"Ada\"", StringComparison.Ordinal) && body.Contains("\"Grace\"", StringComparison.Ordinal), $"paged body '{body}'");
	Check(body.StartsWith("""{"pagination":{"totalCount":null,"pageSize":0,"currentPage":0,"continuationToken":null},""", StringComparison.Ordinal),
		$"paged pagination '{body}'");
	Check(paged.Content.Headers.ContentType?.CharSet == "utf-8", $"paged charset '{paged.Content.Headers.ContentType}'");
}

// Pagination requests: the next page is linked with a token signed by Data Protection; an unsigned token or a page size
// of zero is a 400.
string? next = null;
using (HttpResponseMessage first = await http.GetAsync(new Uri("/paged-page?pageSize=1&sort=name", UriKind.Relative)).ConfigureAwait(false))
{
	Expect(first, HttpStatusCode.OK, "application/json", "first page");
	string link = first.Headers.TryGetValues("Link", out IEnumerable<string>? values) ? string.Join(",", values) : string.Empty;
	Check(link.StartsWith("<http://127.0.0.1:5199/paged-page?pageSize=1&sort=name&continuationToken=", StringComparison.Ordinal)
		&& link.EndsWith(">; rel=\"next\"", StringComparison.Ordinal), $"next link '{link}'");
	next = link.Length > 2 ? link[1..link.IndexOf('>', StringComparison.Ordinal)] : null;
	string firstBody = await first.Content.ReadAsStringAsync().ConfigureAwait(false);
	Check(firstBody.Contains("\"Ada\"", StringComparison.Ordinal) && !firstBody.Contains("\"Grace\"", StringComparison.Ordinal), $"first page holds one row '{firstBody}'");
}

// The Link token is signed: it does not parse without the protector.
Check(next is not null && next.Contains("continuationToken=", StringComparison.Ordinal), "the first page links the next page with a token");
string linkedToken = next is null || !next.Contains("continuationToken=", StringComparison.Ordinal) ? string.Empty : next[(next.IndexOf("continuationToken=", StringComparison.Ordinal) + "continuationToken=".Length)..];
bool unsignedParse = false;
try
{
	_ = ContinuationToken.Parse(Uri.UnescapeDataString(linkedToken));
}
catch (CursorTokenException)
{
	unsignedParse = true;
}

Check(unsignedParse, "the linked token is signed");

using (HttpResponseMessage second = await http.GetAsync(new Uri(next ?? "/missing-link", UriKind.RelativeOrAbsolute)).ConfigureAwait(false))
{
	Expect(second, HttpStatusCode.OK, "application/json", "linked page");
	string secondBody = await second.Content.ReadAsStringAsync().ConfigureAwait(false);
	Check(secondBody.Contains("\"Grace\"", StringComparison.Ordinal) && !secondBody.Contains("\"Ada\"", StringComparison.Ordinal), $"linked page rows '{secondBody}'");
	Check(!second.Headers.Contains("Link"), "the last page has no Link");
}

using (HttpResponseMessage garbage = await http.GetAsync(new Uri("/paged-page?continuationToken=not-a-token", UriKind.Relative)).ConfigureAwait(false))
{
	Expect(garbage, HttpStatusCode.BadRequest, "application/problem+json", "garbage token");
}

using (HttpResponseMessage tampered = await http.GetAsync(new Uri("/paged-page?continuationToken=" + Uri.EscapeDataString(Tamper(Uri.UnescapeDataString(linkedToken))), UriKind.Relative)).ConfigureAwait(false))
{
	Expect(tampered, HttpStatusCode.BadRequest, "application/problem+json", "tampered token");
}

using (HttpResponseMessage forged = await http.GetAsync(new Uri("/paged-page?continuationToken=" + ContinuationToken.ForOffset(1).Format(), UriKind.Relative)).ConfigureAwait(false))
{
	Expect(forged, HttpStatusCode.BadRequest, "application/problem+json", "unsigned token");
}

using (HttpResponseMessage zero = await http.GetAsync(new Uri("/paged-page?pageSize=0", UriKind.Relative)).ConfigureAwait(false))
{
	Expect(zero, HttpStatusCode.BadRequest, "application/problem+json", "page size zero");
}

// The endpoint declares the paged response body to OpenAPI.
Endpoint pagedEndpoint = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
	.First(endpoint => endpoint is RouteEndpoint { RoutePattern.RawText: "/paged-page" });
Check(pagedEndpoint.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>().Any(metadata => metadata.StatusCode == 200 && metadata.Type == typeof(AsyncPagedEnvelope<Order>)),
	"paged metadata describes the envelope");

// The response metadata describes the result's value (WithXResultSupport), not Result<T>.
Endpoint helloEndpoint = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
	.First(endpoint => endpoint is RouteEndpoint { RoutePattern.RawText: "/hello/{name}" });
Check(helloEndpoint.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>().Any(metadata => metadata.StatusCode == 200 && metadata.Type == typeof(string)),
	"hello metadata describes string");

await app.StopAsync().ConfigureAwait(false);

foreach (string failure in failures)
{
	Console.WriteLine($"FAIL {failure}");
}

Console.WriteLine(failures.Count == 0 ? "AotProbe.Web: all checks passed" : $"AotProbe.Web: {failures.Count} check(s) failed");
return failures.Count == 0 ? 0 : 1;

void Expect(HttpResponseMessage response, HttpStatusCode status, string mediaType, string what)
{
	string actual = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
	Check(response.StatusCode == status && actual == mediaType, $"{what}: {(int)response.StatusCode} {actual}, expected {(int)status} {mediaType}");
}

static string Tamper(string token) => (token[0] == 'A' ? 'B' : 'A') + token[1..];

void Check(bool condition, string what)
{
	if (!condition)
	{
		failures.Add(what);
	}
}

/// <summary>A singleton the route receives through its constructor.</summary>
internal sealed class Greeter
{
	public string Greet(string name) => $"hello {name}";
}

/// <summary>The routes, registered by the generated <c>AddXMinimalEndpointRoutesGenerated</c>.</summary>
internal sealed class ProbeRoutes(Greeter greeter) : IMinimalEndpointRoute
{
	public void AddRoutes(IEndpointRouteBuilder app)
	{
		app.MapGet("/hello/{name}", (string name) => Result.Success(greeter.Greet(name))).WithXResultSupport();
		app.MapPost("/orders", (Order order) => Result.Created(order)).WithXValidationSupport().WithXResultSupport();
		app.MapPost("/signups", (Signup signup) => Result.Created(signup)).WithXValidationSupport().WithXResultSupport();
		app.MapGet("/missing/{id}", (int id) => Result.Failure(HttpStatusCode.NotFound)).WithXResultSupport();
		app.MapGet("/files/{name}", (string name) => ReadFile(name)).WithXResultSupport();
		app.MapGet("/moved", () => Result.Success(HttpStatusCode.Found).WithLocation(new Uri("/hello/ada", UriKind.Relative))).WithXResultSupport();
		app.MapGet("/quote/{id}", async (int id, IMediator mediator, CancellationToken cancellationToken) =>
			Result.Success(await mediator.SendAsync<Quote, int>(new Quote(id), cancellationToken).ConfigureAwait(false))).WithXResultSupport();
		app.MapPost("/ship/{name}", async (string name, IMediator mediator, CancellationToken cancellationToken) =>
		{
			await mediator.SendAsync(new Ship(name), cancellationToken).ConfigureAwait(false);
			return Result.Success();
		}).WithXResultSupport();
		app.MapPost("/payments", async (Payment payment, IMediator mediator, CancellationToken cancellationToken) =>
			await mediator.SendAsync<Payment, Result<string>>(payment, cancellationToken).ConfigureAwait(false))
			.WithXIdempotencySupport()
			.WithXResultSupport();
		app.MapGet("/paged-orders", () => Orders().ToAsyncPagedEnumerable()).WithXAsyncPagedSupport<Order>();
		app.MapGet("/paged-page", (int? pageSize, string? continuationToken, IOptions<PaginationLimits> limits, ICursorTokenProtector protector) =>
		{
			PageRequest page = Pagination.FromRequest(pageSize, continuationToken, limits.Value, protector);
			int offset = page.GetOffset();
			string? next = offset + page.PageSize < Rows.Length ? ContinuationToken.ForOffset(offset + page.PageSize).Format(protector) : null;
			return Slice(offset, page.PageSize).ToAsyncPagedEnumerable(Pagination.Create(page.PageSize, 1, next));
		}).WithXAsyncPagedSupport<Order>();
	}

	private static readonly Order[] Rows = [new("Ada"), new("Grace")];

	private static async IAsyncEnumerable<Order> Slice(int offset, int count)
	{
		await Task.Yield();
		for (int index = offset; index < Math.Min(Rows.Length, (long)offset + count); index++)
		{
			yield return Rows[index];
		}
	}

	// The application maps a missing file to 404 (IExceptionStatusMapper); the built-in mapping answers 500.
	private static Result<string> ReadFile(string name) => throw new FileNotFoundException("No such file.", name);

	private static async IAsyncEnumerable<Order> Orders()
	{
		yield return new Order("Ada");
		await Task.Yield();
		yield return new Order("Grace");
	}
}

internal sealed record Order(string Name) : IRequiresValidation;

internal sealed record Signup : IRequiresValidation
{
	[Required, EmailAddress] public string? Email { get; init; }
	[Required, JsonPropertyName("nick_name")] public string? Nick { get; init; }
}

internal sealed class OrderValidator : Validator<Order>
{
	public override IReadOnlyCollection<ValidationResult> Validate(Order instance) =>
		string.IsNullOrEmpty(instance.Name) ? [new ValidationResult("Name is required.", ["Name"])] : [];
}

internal sealed record Quote(int Id) : IRequest<int>, IRequiresValidation, IRequiresDataUnitOfWork;

internal sealed class QuoteValidator : Validator<Quote>
{
	public override IReadOnlyCollection<ValidationResult> Validate(Quote instance) =>
		instance.Id > 0 ? [] : [new ValidationResult("Id must be positive.", ["Id"])];
}

internal sealed class QuoteHandler : IRequestHandler<Quote, int>
{
	public ValueTask<int> HandleAsync(Quote request, CancellationToken cancellationToken = default) => new(request.Id * 6);
}

internal sealed record Ship(string Name) : IRequest, IRequiresValidation, IRequiresDataUnitOfWork;

internal sealed class ShipValidator : Validator<Ship>
{
	public override IReadOnlyCollection<ValidationResult> Validate(Ship instance) =>
		string.IsNullOrEmpty(instance.Name) ? [new ValidationResult("Name is required.", ["Name"])] : [];
}

internal sealed class ShipHandler : IRequestHandler<Ship>
{
	public ValueTask HandleAsync(Ship request, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
}

internal sealed record Payment(int Amount) : IRequest<Result<string>>, IIdempotentRequest, IRequiresDataUnitOfWork
{
	public string IdempotencyKey { get; init; } = "";
}

internal sealed class PaymentLog
{
	private int _payments;

	public int Payments => Volatile.Read(ref _payments);

	public int Next() => Interlocked.Increment(ref _payments);
}

internal sealed class PaymentHandler(PaymentLog log) : IRequestHandler<Payment, Result<string>>
{
	public ValueTask<Result<string>> HandleAsync(Payment request, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult(Result.Success($"payment {log.Next()}"));
}

/// <summary>
/// An in-memory store, never expiring and with a no-op purge: the probe's unit of work has no database. The
/// console probe's <c>idempotency-sqlite</c> stage exercises <c>DataIdempotencyStore</c>.
/// </summary>
internal sealed class ProbeIdempotencyStore : IIdempotencyStore
{
	private readonly ConcurrentDictionary<(string, string, string?), IdempotencyEntry> _entries = new();

	public ValueTask<IdempotencyEntry?> FindAsync(
		string key,
		string requestName,
		string? scope,
		CancellationToken cancellationToken) =>
		ValueTask.FromResult(
			_entries.TryGetValue((key, requestName, scope), out IdempotencyEntry? entry) ? entry : null);

	public ValueTask SaveAsync(IdempotencyEntry entry, CancellationToken cancellationToken) =>
		_entries.TryAdd((entry.Key, entry.RequestName, entry.Scope), entry)
			? ValueTask.CompletedTask
			: throw new InvalidOperationException("The key is taken.");

	public ValueTask<int> PurgeExpiredAsync(int batchSize, CancellationToken cancellationToken) =>
		ValueTask.FromResult(0);
}

/// <summary>Counts the commits of the unit-of-work behavior.</summary>
internal sealed class CommitLog
{
	private int _commits;

	public int Commits => Volatile.Read(ref _commits);

	public void Committed() => Interlocked.Increment(ref _commits);
}

internal sealed class ProbeUnitOfWork(CommitLog log) : IDataUnitOfWork
{
	public IDataConnectionScope ConnectionScope => throw new NotSupportedException();
	public IDataTransaction? CurrentTransaction => null;
	public bool HasActiveTransaction => false;

	public Task<IDataTransaction> BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted, CancellationToken cancellationToken = default) =>
		Task.FromResult<IDataTransaction>(new ProbeTransaction(log));

	public IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted) => new ProbeTransaction(log);

	public IDataRepository<TEntity> GetRepository<TEntity>() where TEntity : class => throw new NotSupportedException();

	public void Dispose() { }

	public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class ProbeTransaction(CommitLog log) : IDataTransaction
{
	public DbTransaction DbTransaction => throw new NotSupportedException();
	public IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;
	public bool IsCompleted => IsCommitted || IsRolledBack;
	public bool IsCommitted { get; private set; }
	public bool IsRolledBack { get; private set; }

	public void OnCommitted(Action callback) { }
	public void OnCommitted(Func<CancellationToken, ValueTask> callback) { }

	public Task CommitAsync(CancellationToken cancellationToken = default)
	{
		Commit();
		return Task.CompletedTask;
	}

	public void Commit()
	{
		IsCommitted = true;
		log.Committed();
	}

	public Task RollbackAsync(CancellationToken cancellationToken = default)
	{
		Rollback();
		return Task.CompletedTask;
	}

	public void Rollback() => IsRolledBack = true;

	public void Dispose() { }

	public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Order))]
[JsonSerializable(typeof(Payment))]
// Every result type an endpoint declares (the library declares none): the Request Delegate Generator asks for the
// metadata of each declared return type when it builds the endpoints.
[JsonSerializable(typeof(Result))]
[JsonSerializable(typeof(Result<string>))]
[JsonSerializable(typeof(Result<int>))]
[JsonSerializable(typeof(Result<Order>))]
[JsonSerializable(typeof(Signup))]
[JsonSerializable(typeof(Result<Signup>))]
// The Request Delegate Generator resolves the metadata of every declared return type when it builds the endpoints,
// even one the paged filter replaces: without it, every endpoint fails.
[JsonSerializable(typeof(IAsyncPagedEnumerable<Order>))]
[JsonSerializable(typeof(AsyncPagedEnvelope<Order>))]
internal sealed partial class ProbeJsonContext : JsonSerializerContext;

/// <summary>The application's mapping: a missing file is a 404 (the built-in mapping answers 500).</summary>
internal sealed class ProbeStatusMapper : IExceptionStatusMapper
{
	public bool TryGetStatusCode(Exception exception, out HttpStatusCode statusCode)
	{
		statusCode = HttpStatusCode.NotFound;
		return exception is FileNotFoundException;
	}
}
