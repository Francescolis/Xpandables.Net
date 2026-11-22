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
using System.Events.Data.Scripts;
using System.Events.IntegrationEvents;
using System.Net;
using System.Net.Http.Json;
using System.Sagas;
using System.Sagas.Data;
using System.Sagas.Tests.Support;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AspNetCore.Sagas.Tests;

/// <summary>The operations endpoints over the real stack on SQLite, behind an authorization policy.</summary>
public sealed class OperationsEndpointsTests : IAsyncLifetime
{
	private readonly string _file = Path.Combine(Path.GetTempPath(), $"ops-{Guid.NewGuid():N}.db");
	private readonly Participants _script = new() { PaymentSilent = true };
	private WebApplication? _app;
	private HttpClient? _client;

	private HttpClient Client => _client!;

	private IServiceProvider Services => _app!.Services;

	public async Task InitializeAsync()
	{
		await using (var connection = new SqliteConnection($"Data Source={_file};Pooling=False"))
		{
			await connection.OpenAsync();
			await using SqliteCommand create = connection.CreateCommand();
			create.CommandText = new SqliteEventTableScripts().GetCreateAllTablesScript() + Environment.NewLine
				+ SagaTableScriptProviders.Sqlite.GetCreateTablesScript();
			_ = await create.ExecuteNonQueryAsync();
		}

		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
		_ = builder.WebHost.UseTestServer();
		IServiceCollection services = builder.Services;
		_ = services.AddXData(data => data.UseDataSource(
			SqliteFactory.Instance.CreateDataSource($"Data Source={_file};Pooling=False;Default Timeout=30"), SqlDialect.SQLite));
		_ = services.AddXAspNetCoreSagasTestsCacheTypes();
		var options = new JsonSerializerOptions();
		options.TypeInfoResolverChain.Add(TestJsonContext.Default);
		options.TypeInfoResolverChain.Add(SagaJsonContext.Default);
		_ = services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(options));
		_ = services.AddSingleton(_script);
		_ = services
			.AddXEventConverterProvider()
			.AddXEventConverters()
			.AddXOutboxStore()
			.AddXInboxStore()
			.AddXScheduler()
			.AddXSagas()
			.AddXSaga<OrderSaga>()
			.AddXIntegrationEventConsumer<ProcessPaymentRequested, PaymentsParticipant>()
			.AddXIntegrationEventConsumer<RefundPaymentRequested, RefundsParticipant>();
		_ = services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, HeaderAuthentication>("Test", _ => { });
		_ = services.AddAuthorizationBuilder().AddPolicy("ops", policy => policy.RequireAuthenticatedUser());

		_app = builder.Build();
		_ = _app.UseAuthentication().UseAuthorization();
		_ = _app.MapXSagaOperations("ops");
		_ = _app.MapXEventOperations("ops");
		await _app.StartAsync();
		_client = _app.GetTestClient();
		_client.DefaultRequestHeaders.Add("X-Test-User", "alice");
	}

	public async Task DisposeAsync()
	{
		_client?.Dispose();
		if (_app is not null)
		{
			await _app.DisposeAsync();
		}

		SqliteConnection.ClearAllPools();
		File.Delete(_file);
	}

	private async Task<Guid> StartOrderAsync()
	{
		var orderId = Guid.CreateVersion7();
		await using (AsyncServiceScope scope = Services.CreateAsyncScope())
		{
			await scope.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync([new OrderPlaced { OrderId = orderId, Total = 3m }]);
		}

		await RelayAsync();
		await using AsyncServiceScope read = Services.CreateAsyncScope();
		return (await read.ServiceProvider.GetRequiredService<ISagaStore>().FindAsync("Test.Order", "k:" + orderId.ToString("N")))!.Instance.Id;
	}

	private async Task RelayAsync()
	{
		IScheduler scheduler = Services.GetRequiredService<IScheduler>();
		for (int run = 0; run < 10; run++)
		{
			_ = await scheduler.ScheduleAsync();
		}
	}

	[Fact]
	public async Task WithoutAnAuthenticatedUser_EveryEndpointIsRefused()
	{
		using var anonymous = _app!.GetTestClient();

		Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(new Uri("/_ops/sagas", UriKind.Relative))).StatusCode);
		Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(new Uri("/_ops/events/outbox", UriKind.Relative))).StatusCode);
	}

	[Fact]
	public void APolicy_IsRequired() =>
		Assert.Throws<ArgumentException>(() => _app!.MapXSagaOperations(" "));

	[Fact]
	public async Task TheInstances_TheirHistory_AndTheDefinitions_AreListed()
	{
		Guid sagaId = await StartOrderAsync();

		using JsonDocument list = JsonDocument.Parse(await Client.GetStringAsync(new Uri("/_ops/sagas?status=running&take=10", UriKind.Relative)));
		JsonElement first = Assert.Single(list.RootElement.EnumerateArray());
		Assert.Equal(sagaId, first.GetProperty("id").GetGuid());
		Assert.Equal("Running", first.GetProperty("status").GetString());

		using JsonDocument instance = JsonDocument.Parse(await Client.GetStringAsync(new Uri($"/_ops/sagas/{sagaId}", UriKind.Relative)));
		Assert.Equal("Payment", instance.RootElement.GetProperty("currentState").GetString());

		using JsonDocument history = JsonDocument.Parse(await Client.GetStringAsync(new Uri($"/_ops/sagas/{sagaId}/history", UriKind.Relative)));
		Assert.Equal("Created", history.RootElement[0].GetProperty("kind").GetString());

		using JsonDocument counts = JsonDocument.Parse(await Client.GetStringAsync(new Uri("/_ops/sagas/counts?name=Test.Order", UriKind.Relative)));
		Assert.Equal(1, counts.RootElement.GetProperty("Running").GetInt64());

		using JsonDocument definitions = JsonDocument.Parse(await Client.GetStringAsync(new Uri("/_ops/sagas/definitions", UriKind.Relative)));
		Assert.Equal("Test.Order", Assert.Single(definitions.RootElement.EnumerateArray()).GetProperty("name").GetString());

		string diagram = await Client.GetStringAsync(new Uri("/_ops/sagas/definitions/Test.Order/1/diagram", UriKind.Relative));
		Assert.StartsWith("stateDiagram-v2", diagram, StringComparison.Ordinal);

		Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync(new Uri($"/_ops/sagas/{Guid.CreateVersion7()}", UriKind.Relative))).StatusCode);
		Assert.Equal(HttpStatusCode.BadRequest, (await Client.GetAsync(new Uri("/_ops/sagas?status=dormant", UriKind.Relative))).StatusCode);
	}

	[Fact]
	public async Task ACancellation_IsEnqueuedToTheSaga_AndRecordsTheOperator()
	{
		Guid sagaId = await StartOrderAsync();

		HttpResponseMessage accepted = await Client.PostAsJsonAsync(new Uri($"/_ops/sagas/{sagaId}/cancel", UriKind.Relative), new { reason = "fraud" });
		Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
		await RelayAsync();

		await using AsyncServiceScope scope = Services.CreateAsyncScope();
		SagaInstance instance = (await scope.ServiceProvider.GetRequiredService<ISagaManager>().GetAsync(sagaId))!;
		Assert.Equal(SagaStatus.Compensated, instance.Status);
		IReadOnlyList<SagaHistoryRecord> history = await scope.ServiceProvider.GetRequiredService<ISagaAuditStore>().ReadAsync(sagaId);
		Assert.Contains(history, record => record is { Kind: SagaHistoryKind.Cancelled, Detail: "fraud (alice)" });

		Assert.Equal(HttpStatusCode.NotFound,
			(await Client.PostAsJsonAsync(new Uri($"/_ops/sagas/{Guid.CreateVersion7()}/cancel", UriKind.Relative), new { reason = "x" })).StatusCode);
		Assert.Equal(HttpStatusCode.BadRequest,
			(await Client.PostAsJsonAsync(new Uri($"/_ops/sagas/{sagaId}/cancel", UriKind.Relative), new { other = 1 })).StatusCode);
		Assert.Equal(HttpStatusCode.Accepted,
			(await Client.PostAsync(new Uri($"/_ops/sagas/{sagaId}/retry", UriKind.Relative), content: null)).StatusCode);   // ignored by the saga: not failed
	}

	[Fact]
	public async Task TheDeadLetters_CanBeListedRequeuedAndPurged()
	{
		using JsonDocument counts = JsonDocument.Parse(await Client.GetStringAsync(new Uri("/_ops/events/outbox", UriKind.Relative)));
		Assert.Equal(0, counts.RootElement.GetProperty("parked").GetInt64());

		using JsonDocument parked = JsonDocument.Parse(await Client.GetStringAsync(new Uri("/_ops/events/outbox/parked?take=5", UriKind.Relative)));
		Assert.Empty(parked.RootElement.EnumerateArray());
		using JsonDocument suspended = JsonDocument.Parse(await Client.GetStringAsync(new Uri("/_ops/events/inbox/suspended?consumer=saga:Test.Order", UriKind.Relative)));
		Assert.Empty(suspended.RootElement.EnumerateArray());

		Assert.Equal(HttpStatusCode.NotFound,
			(await Client.PostAsync(new Uri($"/_ops/events/outbox/parked/{Guid.CreateVersion7()}/requeue", UriKind.Relative), content: null)).StatusCode);
		using JsonDocument requeued = JsonDocument.Parse(await (await Client.PostAsync(new Uri("/_ops/events/outbox/parked/requeue", UriKind.Relative), content: null)).Content.ReadAsStringAsync());
		Assert.Equal(0, requeued.RootElement.GetProperty("count").GetInt32());
		Assert.Equal(HttpStatusCode.BadRequest,
			(await Client.PostAsync(new Uri($"/_ops/events/inbox/suspended/{Guid.CreateVersion7()}/requeue", UriKind.Relative), content: null)).StatusCode);
		Assert.Equal(HttpStatusCode.BadRequest, (await Client.DeleteAsync(new Uri("/_ops/events/outbox/parked", UriKind.Relative))).StatusCode);
		Assert.Equal(HttpStatusCode.OK, (await Client.DeleteAsync(new Uri("/_ops/events/inbox/suspended?olderThan=2026-01-01T00:00:00Z", UriKind.Relative))).StatusCode);
		Assert.Equal(HttpStatusCode.BadRequest, (await Client.GetAsync(new Uri("/_ops/events/outbox/parked?take=0", UriKind.Relative))).StatusCode);
	}

	/// <summary>Authenticates the user named by the <c>X-Test-User</c> header.</summary>
	private sealed class HeaderAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
		: AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
	{
		protected override Task<AuthenticateResult> HandleAuthenticateAsync()
		{
			if (Request.Headers["X-Test-User"].ToString() is not { Length: > 0 } user)
			{
				return Task.FromResult(AuthenticateResult.NoResult());
			}

			var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, user)], Scheme.Name);
			return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
		}
	}
}
