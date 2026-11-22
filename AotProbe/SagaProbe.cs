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
using System.Data;
using System.Events;
using System.Events.IntegrationEvents;
using System.Sagas;
using System.Sagas.Data;
using System.Text.Json;
using System.Text.Json.Serialization;

using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AotProbe;

/// <summary>
/// Xpandables.Sagas end to end on in-memory SQLite: the saga registered through its builder's generic methods (closed inbox
/// consumers, a generic virtual method), two orders relayed in process through the outbox and the inbox, one completed and
/// one compensated, then the store's monitoring queries, the definition's diagram and the test harness.
/// </summary>
internal static class SagaProbe
{
	public static async Task ExerciseAsync()
	{
		const string ConnectionString = "Data Source=aotprobe-sagas;Mode=Memory;Cache=Shared";
		await using SqliteConnection keepAlive = new(ConnectionString);
		await keepAlive.OpenAsync().ConfigureAwait(false);
		await using (SqliteCommand create = keepAlive.CreateCommand())
		{
			create.CommandText = new System.Events.Data.Scripts.SqliteEventTableScripts().GetCreateAllTablesScript()
				+ Environment.NewLine + SagaTableScriptProviders.Sqlite.GetCreateTablesScript();
			await create.ExecuteNonQueryAsync().ConfigureAwait(false);
		}

		var options = new JsonSerializerOptions();
		options.TypeInfoResolverChain.Add(ProbeSagaJsonContext.Default);
		options.TypeInfoResolverChain.Add(SagaJsonContext.Default);

		ServiceCollection services = new();
		services.AddOptions();
		services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
		services.AddXData(data => data.UseDataSource(SqliteFactory.Instance.CreateDataSource(ConnectionString), SqlDialect.SQLite));
		services.AddXAotProbeCacheTypes();
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(options));
		services.AddXEventConverterProvider();
		services.AddXEventConverters();
		services.AddXOutboxStore();
		services.AddXInboxStore();
		services.AddXScheduler();
		services.AddXSagas();
		services.AddXSaga<ProbeOrderSaga>();
		services.AddSingleton<ProbeRefunds>();
		services.AddXIntegrationEventConsumer<ProbeChargeRequested, ProbeChargeParticipant>();
		services.AddXIntegrationEventConsumer<ProbeShipRequested, ProbeShipParticipant>();
		services.AddXIntegrationEventConsumer<ProbeRefundRequested, ProbeRefundParticipant>();

		await using ServiceProvider provider = services.BuildServiceProvider();
		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			await scope.ServiceProvider.GetRequiredService<IOutboxStore>()
				.EnqueueAsync([new ProbeOrderPlaced { OrderId = "ok" }, new ProbeOrderPlaced { OrderId = "fail" }])
				.ConfigureAwait(false);
		}

		IScheduler scheduler = provider.GetRequiredService<IScheduler>();
		for (int run = 0; run < 10; run++)
		{
			_ = await scheduler.ScheduleAsync().ConfigureAwait(false);
		}

		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			ISagaStore store = scope.ServiceProvider.GetRequiredService<ISagaStore>();
			SagaLookup? completed = await store.FindAsync("Probe.Order", "k:ok").ConfigureAwait(false);
			SagaLookup? compensated = await store.FindAsync("Probe.Order", "k:fail").ConfigureAwait(false);
			Require(completed?.Instance.Status == SagaStatus.Completed, "saga completed through the relay");
			Require(compensated?.Instance.Status == SagaStatus.Compensated, "saga compensated through the relay");
			Require(provider.GetRequiredService<ProbeRefunds>().Count == 1, "compensation sent once");

			IReadOnlyDictionary<SagaStatus, long> counts = await store.CountByStatusAsync(null).ConfigureAwait(false);
			Require(counts[SagaStatus.Completed] == 1 && counts[SagaStatus.Compensated] == 1, "count by status");
			Require((await store.ReadHistoryAsync(completed!.Instance.Id).ConfigureAwait(false)).Count > 0, "history read");
			int listed = 0;
			await foreach (SagaInstance _ in store.QueryAsync(new SagaQuery { Name = "Probe.Order" }).ConfigureAwait(false))
			{
				listed++;
			}

			Require(listed == 2, "paged query");
		}

		ISagaDefinition definition = provider.GetRequiredService<ISagaRegistry>().Get(typeof(ProbeOrderSaga));
		Require(definition.ToMermaid().Contains("[*] --> Charge", StringComparison.Ordinal), "definition diagram");

		var harness = new SagaTestHarness<ProbeOrderSaga, ProbeOrderData>(ProbeSagaJsonContext.Default);
		harness.Publish(new ProbeOrderPlaced { OrderId = "harness" });
		harness.Reply(harness.LastSent<ProbeChargeRequested>(), new ProbeCharged { OrderId = "harness" });
		Require(harness.Instance.CurrentState == "Ship", "test harness");
	}

	/// <summary>
	/// The operations endpoints (MapXSagaOperations, MapXEventOperations) on Kestrel: plain request delegates writing
	/// source-generated JSON, behind an authorization policy.
	/// </summary>
	public static async Task ExerciseOperationsEndpointsAsync()
	{
		const string ConnectionString = "Data Source=aotprobe-sagas-ops;Mode=Memory;Cache=Shared";
		await using SqliteConnection keepAlive = new(ConnectionString);
		await keepAlive.OpenAsync().ConfigureAwait(false);
		await using (SqliteCommand create = keepAlive.CreateCommand())
		{
			create.CommandText = new System.Events.Data.Scripts.SqliteEventTableScripts().GetCreateAllTablesScript()
				+ Environment.NewLine + SagaTableScriptProviders.Sqlite.GetCreateTablesScript();
			await create.ExecuteNonQueryAsync().ConfigureAwait(false);
		}

		var options = new JsonSerializerOptions();
		options.TypeInfoResolverChain.Add(ProbeSagaJsonContext.Default);
		options.TypeInfoResolverChain.Add(SagaJsonContext.Default);

		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
		builder.WebHost.UseUrls("http://127.0.0.1:5198");
		builder.Logging.ClearProviders();
		IServiceCollection services = builder.Services;
		services.AddXData(data => data.UseDataSource(SqliteFactory.Instance.CreateDataSource(ConnectionString), SqlDialect.SQLite));
		services.AddXAotProbeCacheTypes();
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(options));
		services.AddXEventConverterProvider().AddXEventConverters().AddXOutboxStore().AddXInboxStore().AddXSagas().AddXSaga<ProbeOrderSaga>();
		services.AddAuthentication("Probe").AddScheme<AuthenticationSchemeOptions, ProbeHeaderAuthentication>("Probe", _ => { });
		services.AddAuthorizationBuilder().AddPolicy("ops", policy => policy.RequireAuthenticatedUser());

		await using WebApplication app = builder.Build();
		app.UseAuthentication();
		app.UseAuthorization();
		app.MapXSagaOperations("ops");
		app.MapXEventOperations("ops");
		await app.StartAsync().ConfigureAwait(false);

		using HttpClient anonymous = new() { BaseAddress = new Uri("http://127.0.0.1:5198") };
		using HttpClient http = new() { BaseAddress = new Uri("http://127.0.0.1:5198") };
		http.DefaultRequestHeaders.Add("X-Probe-User", "ops");

		using (HttpResponseMessage refused = await anonymous.GetAsync(new Uri("/_ops/sagas", UriKind.Relative)).ConfigureAwait(false))
		{
			Require(refused.StatusCode == HttpStatusCode.Unauthorized, "operations require the policy");
		}

		string definitions = await http.GetStringAsync(new Uri("/_ops/sagas/definitions", UriKind.Relative)).ConfigureAwait(false);
		Require(definitions.Contains("\"Probe.Order\"", StringComparison.Ordinal), "definitions listed");
		string diagram = await http.GetStringAsync(new Uri("/_ops/sagas/definitions/Probe.Order/1/diagram", UriKind.Relative)).ConfigureAwait(false);
		Require(diagram.StartsWith("stateDiagram-v2", StringComparison.Ordinal), "diagram written");
		string instances = await http.GetStringAsync(new Uri("/_ops/sagas?status=running", UriKind.Relative)).ConfigureAwait(false);
		Require(instances == "[]", "instances listed");
		string counts = await http.GetStringAsync(new Uri("/_ops/events/outbox", UriKind.Relative)).ConfigureAwait(false);
		Require(counts.Contains("\"parked\":0", StringComparison.Ordinal), "outbox counts");
		using (HttpResponseMessage unknown = await http.PostAsync(new Uri($"/_ops/sagas/{Guid.CreateVersion7()}/retry", UriKind.Relative), content: null).ConfigureAwait(false))
		{
			Require(unknown.StatusCode == HttpStatusCode.NotFound, "unknown instance");
		}

		await app.StopAsync().ConfigureAwait(false);
	}

	private static void Require(bool condition, string what)
	{
		if (!condition)
		{
			throw new InvalidOperationException($"saga probe: {what} failed.");
		}
	}
}

[EventName("Probe.OrderPlaced")] internal sealed record ProbeOrderPlaced : IntegrationEvent { public required string OrderId { get; init; } }
[EventName("Probe.ChargeRequested")] internal sealed record ProbeChargeRequested : IntegrationEvent { public required string OrderId { get; init; } }
[EventName("Probe.Charged")] internal sealed record ProbeCharged : IntegrationEvent { public required string OrderId { get; init; } }
[EventName("Probe.RefundRequested")] internal sealed record ProbeRefundRequested : IntegrationEvent { public required string OrderId { get; init; } }
[EventName("Probe.ShipRequested")] internal sealed record ProbeShipRequested : IntegrationEvent { public required string OrderId { get; init; } }
[EventName("Probe.ShipDone")] internal sealed record ProbeShipDone : IntegrationEvent { public required string OrderId { get; init; } }
[EventName("Probe.ShipFailed")] internal sealed record ProbeShipFailed : IntegrationEvent { public required string OrderId { get; init; } }

internal sealed class ProbeOrderData
{
	public string OrderId { get; set; } = string.Empty;
}

[SagaName("Probe.Order")]
internal sealed class ProbeOrderSaga : Saga<ProbeOrderData>
{
	protected override void Configure(ISagaBuilder<ProbeOrderData> saga)
	{
		saga.StartWith<ProbeOrderPlaced>(e => e.OrderId, (context, e) => context.Data.OrderId = e.OrderId);
		saga.Step("Charge")
			.Send(d => new ProbeChargeRequested { OrderId = d.OrderId })
			.On<ProbeCharged>()
			.CompensateWith(d => new ProbeRefundRequested { OrderId = d.OrderId });
		saga.Step("Ship")
			.Send(d => new ProbeShipRequested { OrderId = d.OrderId })
			.On<ProbeShipDone>()
			.FailOn<ProbeShipFailed>(_ => new SagaFailure("no carrier"));
	}
}

internal sealed class ProbeRefunds
{
	public int Count { get; set; }
}

internal sealed class ProbeChargeParticipant(IOutboxStore outbox) : IEventConsumer<ProbeChargeRequested>
{
	public Task ConsumeAsync(ProbeChargeRequested @event, CancellationToken cancellationToken = default) =>
		outbox.EnqueueAsync([new ProbeCharged { OrderId = @event.OrderId }], cancellationToken);
}

internal sealed class ProbeShipParticipant(IOutboxStore outbox) : IEventConsumer<ProbeShipRequested>
{
	public Task ConsumeAsync(ProbeShipRequested @event, CancellationToken cancellationToken = default) =>
		outbox.EnqueueAsync(
			[@event.OrderId == "fail" ? new ProbeShipFailed { OrderId = @event.OrderId } : new ProbeShipDone { OrderId = @event.OrderId }],
			cancellationToken);
}

internal sealed class ProbeRefundParticipant(ProbeRefunds refunds) : IEventConsumer<ProbeRefundRequested>
{
	public Task ConsumeAsync(ProbeRefundRequested @event, CancellationToken cancellationToken = default)
	{
		refunds.Count++;
		return Task.CompletedTask;
	}
}

/// <summary>Authenticates the user named by the <c>X-Probe-User</c> header.</summary>
internal sealed class ProbeHeaderAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
	: AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
	protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
		Task.FromResult(Request.Headers["X-Probe-User"].ToString() is { Length: > 0 } user
			? AuthenticateResult.Success(new AuthenticationTicket(
				new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, user)], Scheme.Name)), Scheme.Name))
			: AuthenticateResult.NoResult());
}

[JsonSerializable(typeof(ProbeOrderData))]
[JsonSerializable(typeof(ProbeOrderPlaced))]
[JsonSerializable(typeof(ProbeChargeRequested))]
[JsonSerializable(typeof(ProbeCharged))]
[JsonSerializable(typeof(ProbeRefundRequested))]
[JsonSerializable(typeof(ProbeShipRequested))]
[JsonSerializable(typeof(ProbeShipDone))]
[JsonSerializable(typeof(ProbeShipFailed))]
internal sealed partial class ProbeSagaJsonContext : JsonSerializerContext;
