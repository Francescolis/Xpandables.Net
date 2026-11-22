using System.Data;
using System.Data.Common;
using System.Events.Data.Scripts;
using System.Events.Generated;
using System.Events.IntegrationEvents;
using System.Sagas;
using System.Sagas.Data;
using System.Security.Claims;
using System.Text.Encodings.Web;

using Marketplace.Api;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

using Npgsql;

using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(args);

string connectionString = builder.Configuration.GetConnectionString("Marketplace")
	?? throw new InvalidOperationException("ConnectionStrings:Marketplace is required.");
NpgsqlDataSource dataSource = NpgsqlDataSource.Create(connectionString);

// JSON: the application's messages and data, and the saga messages of Xpandables.Sagas.
builder.Services
	.AddXJsonSerializerOptions(options =>
	{
		options.SerializerOptions.TypeInfoResolverChain.Insert(0, MarketplaceJsonContext.Default);
		options.SerializerOptions.TypeInfoResolverChain.Add(SagaJsonContext.Default);
	})
	.AddXMarketplaceApiCacheTypes();

// Events: outbox, inbox and relay over PostgreSQL; the participants are inbox consumers (generated registration).
builder.Services
	.AddXData(data => data.UseDataSource(dataSource, SqlDialect.PostgreSql))
	.AddXEventConverterProvider()
	.AddXEventConverters()
	.AddXOutboxStore()
	.AddXInboxStore()
	.AddXScheduler()
	.AddXHostedScheduler()
	.AddXMarketplaceApiEventConsumers()
	.AddXEventRetention();

// Sagas, their health check and their retention.
builder.Services
	.AddXSagas()
	.AddXSaga<OrderSaga>()
	.AddXSagaRetention(retention => retention.Ended = TimeSpan.FromDays(7))
	.AddXSagaHealthCheck();
builder.Services.AddXSchedulerHealthCheck();

// The operations endpoints require an authenticated operator: here, an API key header (use your identity provider).
builder.Services.AddAuthentication("OpsKey").AddScheme<AuthenticationSchemeOptions, OpsKeyAuthentication>("OpsKey", _ => { });
builder.Services.AddAuthorizationBuilder().AddPolicy("ops", policy => policy.RequireAuthenticatedUser());

// OpenTelemetry: traces and metrics to the OTLP endpoint (OTEL_EXPORTER_OTLP_ENDPOINT, the Aspire dashboard), and the
// metrics also to Prometheus's OTLP receiver when PROMETHEUS_OTLP_ENDPOINT is set.
string? prometheus = builder.Configuration["PROMETHEUS_OTLP_ENDPOINT"];
builder.Services.AddOpenTelemetry()
	.ConfigureResource(resource => resource.AddService("marketplace-api"))
	.WithTracing(tracing => tracing
		.AddSource("Xpandables.Sagas", "Xpandables.Events", "Xpandables.Data")
		.AddOtlpExporter())
	.WithMetrics(metrics =>
	{
		_ = metrics.AddMeter("Xpandables.Sagas", "Xpandables.Events", "Xpandables.Data").AddOtlpExporter();
		if (prometheus is not null)
		{
			_ = metrics.AddOtlpExporter("prometheus", exporter =>
			{
				exporter.Endpoint = new Uri(prometheus);
				exporter.Protocol = OtlpExportProtocol.HttpProtobuf;
			});
		}
	});

WebApplication app = builder.Build();

// The event and saga tables (created when missing; a migration tool does this in production).
await using (DbConnection connection = await dataSource.OpenConnectionAsync())
{
	await using DbCommand create = connection.CreateCommand();
	create.CommandText = EventTableScriptProviders.PostgreSql.GetCreateAllTablesScript() + Environment.NewLine
		+ SagaTableScriptProviders.PostgreSql.GetCreateTablesScript();
	_ = await create.ExecuteNonQueryAsync();
}

app.UseAuthentication();
app.UseAuthorization();

// Places an order: its saga starts when the relay delivers OrderPlaced.
app.MapPost("/orders", async (PlaceOrder order, IOutboxStore outbox, IEventSchedulerTrigger trigger, CancellationToken cancellationToken) =>
{
	var orderId = Guid.CreateVersion7();
	await outbox.EnqueueAsync([new OrderPlaced { OrderId = orderId, Total = order.Total, Scenario = order.Scenario }], cancellationToken);
	trigger.Signal();
	return TypedResults.Accepted($"/orders/{orderId}", new OrderAccepted(orderId));
});

// The saga of an order.
app.MapGet("/orders/{orderId:guid}", async (Guid orderId, ISagaStore store, CancellationToken cancellationToken) =>
	await store.FindAsync("Marketplace.Order", "k:" + orderId.ToString("N"), cancellationToken) is { } lookup
		? Results.Ok(new OrderAccepted(lookup.Instance.Id))
		: Results.NotFound());

// A demo load: orders with every outcome, to feed the dashboards.
app.MapPost("/demo/load", async (int? orders, IOutboxStore outbox, IEventSchedulerTrigger trigger, CancellationToken cancellationToken) =>
{
	int count = Math.Clamp(orders ?? 100, 1, 10_000);
	Scenario[] scenarios = Enum.GetValues<Scenario>();
	List<IIntegrationEvent> placed = [.. Enumerable.Range(0, count).Select(index => new OrderPlaced
	{
		OrderId = Guid.CreateVersion7(),
		Total = Random.Shared.Next(5, 500),
		// Two orders in three succeed; the others spread over the failures.
		Scenario = index % 3 == 0 ? scenarios[Random.Shared.Next(1, scenarios.Length)] : Scenario.Succeeds,
	})];
	foreach (IIntegrationEvent[] batch in placed.Chunk(500))
	{
		await outbox.EnqueueAsync(batch, cancellationToken);
	}

	trigger.Signal();
	return TypedResults.Accepted("/_ops/sagas", new LoadStarted(count));
});

app.MapHealthChecks("/health");
app.MapXSagaOperations("ops");
app.MapXEventOperations("ops");

await app.RunAsync();

/// <summary>Authenticates an operator presenting the configured <c>X-Ops-Key</c> header (Operations:Key).</summary>
internal sealed class OpsKeyAuthentication(
	IOptionsMonitor<AuthenticationSchemeOptions> options,
	ILoggerFactory logger,
	UrlEncoder encoder,
	IConfiguration configuration) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
	protected override Task<AuthenticateResult> HandleAuthenticateAsync()
	{
		string? expected = configuration["Operations:Key"];
		if (string.IsNullOrEmpty(expected) || Request.Headers["X-Ops-Key"].ToString() != expected)
		{
			return Task.FromResult(AuthenticateResult.NoResult());
		}

		var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "operator")], Scheme.Name);
		return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
	}
}
