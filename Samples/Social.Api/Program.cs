using System.Data;
using System.Events.Domain;
using System.Events.Generated;
using System.Events.IntegrationEvents;
using System.Handlers;
using System.Handlers.Generated;
using System.Security.Claims;
using System.Text;

using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

using Npgsql;

using Social.Api;
using Social.Api.Domain;
using Social.Api.Features;
using Social.Api.Persistence;
using Social.Api.Security;

WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(args);

string connectionString = builder.Configuration.GetConnectionString("Social")
	?? throw new InvalidOperationException("ConnectionStrings:Social is required.");
// The trimming-friendly builder, with arrays: the event store binds 200 ids or more as one array parameter.
NpgsqlDataSource dataSource = new NpgsqlSlimDataSourceBuilder(connectionString).EnableArrays().Build();
builder.Services.AddSingleton(dataSource);

builder.Services.AddOptions<SecurityOptions>().Bind(builder.Configuration.GetSection("Security")).ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<SecurityOptions>, SecurityOptionsValidator>();
builder.Services.Configure<SchedulerOptions>(builder.Configuration.GetSection("Scheduler"));
builder.Services.Configure<SnapshotOptions>(options => options.SnapshotFrequency = 50);
builder.Services.Configure<EventContextOptions>(options => options.CorrelationIdHeaderName = "X-Correlation-Id");
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<DeletedAccounts>();
builder.Services.AddScoped<Social.Api.Projections.UserNames>();
builder.Services.AddSingleton<TokenService>();

// HTTP JSON, and the IJsonSerializerContext the event store and the paged results serialize through.
builder.Services
	.AddXJsonSerializerOptions(options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, SocialJsonContext.Default))
	.AddXCacheTypesGenerated();

// Data: one connection per request, shared by the read tables and the event store.
builder.Services.AddXData(data => data
	.UseDataSource(dataSource, SqlDialect.PostgreSql)
	.AddRepository<UserRow>()
	.AddRepository<FriendshipRow>()
	.AddRepository<BlockRow>()
	.AddRepository<NotificationRow>());

// Events: aggregates, outbox, scheduler, inbox.
builder.Services
	.AddXEventContextAccessor()
	.AddXEventContextMiddleware()
	.AddXDomainEventEnricher()
	.AddXIntegrationEventEnricher()
	.AddXEventPublisher()
	.AddXSocialApiEventConsumers()
	.AddXEventConverterProvider()
	.AddXEventConverters()
	.AddXAllEventStores()
	.AddXPendingIntegrationEvents()
	.AddXAggregateStore<UserAccount>()
	.AddXAggregateStore<Friendship>()
	.AddXScheduler()
	.AddXHostedScheduler();

// Results, validation, mediator, routes.
builder.Services
	.AddXResultMiddleware()
	.AddXResultProblemDetails()
	.AddXResultEndpointValidator()
	.AddXSocialApiValidators()
	.AddXMediator()
	.AddXSocialApiHandlers(HandlerBehaviors.Validation | HandlerBehaviors.DataUnitOfWork)
	.AddXMinimalEndpointRoutesGenerated();

builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");
builder.Services.AddXSchedulerHealthCheck();

// JWT: issued by TokenService, refused once the account is deleted.
builder.Services
	.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
	.AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
	.Configure<IOptions<SecurityOptions>, DeletedAccounts>((options, security, deleted) =>
	{
		options.MapInboundClaims = false;
		options.TokenValidationParameters = new TokenValidationParameters
		{
			ValidIssuer = security.Value.JwtIssuer,
			ValidateAudience = false,
			IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(security.Value.JwtKey)),
			ClockSkew = TimeSpan.FromSeconds(5),
		};
		options.Events = new JwtBearerEvents
		{
			OnTokenValidated = context =>
			{
				if (!Guid.TryParse(context.Principal?.FindFirstValue("sub"), out Guid id) || deleted.Contains(id))
				{
					context.Fail("The account does not exist.");
				}

				return Task.CompletedTask;
			},
		};
	});
builder.Services.AddAuthorization();

WebApplication app = builder.Build();

await Schema.EnsureAsync(dataSource, CancellationToken.None).ConfigureAwait(false);
await app.Services.GetRequiredService<DeletedAccounts>().LoadAsync(dataSource, CancellationToken.None).ConfigureAwait(false);

app.UseXResultMiddleware();
app.UseXEventContextMiddleware();
app.UseAuthentication();
app.UseAuthorization();
app.MapHealthChecks("/health");
app.UseXMinimalEndpointRoutes();

await app.RunAsync().ConfigureAwait(false);

/// <summary>The entry point, visible to the API tests.</summary>
public partial class Program;
