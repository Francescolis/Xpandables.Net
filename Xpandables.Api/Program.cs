using System.Collections;
using System.Results;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();
builder.Services.AddXMinimalSupport(options => options.ConfigureEndpoint = e => e.WithXResultSupport());
builder.Services.AddXResultMiddleware().AddXResultEndpointValidator().AddXMinimalEndpointRoutes();
builder.Services.AddXResultProblemDetails()
	.AddXJsonSerializerContext()
	.AddXJsonSerializerOptions(options =>
	{
		options.SerializerOptions.PropertyNamingPolicy = null;
		options.SerializerOptions.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull;
		options.SerializerOptions.WriteIndented = true;

		options.SerializerOptions.TypeInfoResolverChain.Add(ElementCollectionContext.Default);
		options.SerializerOptions.TypeInfoResolverChain.Add(ResultJsonContext.Default);
		options.SerializerOptions.TypeInfoResolverChain.Add(PaginationJsonContext.Default);
		options.SerializerOptions.TypeInfoResolverChain.Add(PrimitiveJsonContext.Default);
		options.SerializerOptions.TypeInfoResolverChain.Add(WeatherForecastJsonContext.Default);

		options.SerializerOptions.Converters.Add(new DateOnlyJsonConverter());
		options.SerializerOptions.Converters.Add(new TimeOnlyJsonConverter());
		options.SerializerOptions.Converters.Add(new NullableDateOnlyJsonConverter());
		options.SerializerOptions.Converters.Add(new NullableTimeOnlyJsonConverter());
	});

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
	app.MapOpenApi();
}

app.UseHttpsRedirection();

var summaries = new[]
{
	"Freezing", "Bracing", "Chilly", "Cool", "Mild", "Warm", "Balmy", "Hot", "Sweltering", "Scorching"
};

app.MapGet("/weatherforecast", () =>
{
#pragma warning disable CA5394 // Do not use insecure randomness
	WeatherForecast[] forecast = [.. Enumerable.Range(1, 5).Select(index =>
		new WeatherForecast
		(
			DateOnly.FromDateTime(DateTime.Now.AddDays(index)),
			Random.Shared.Next(-20, 55),
			summaries[Random.Shared.Next(summaries.Length)]
		))];
#pragma warning restore CA5394 // Do not use insecure randomness
	return Result.Success(forecast);
})
.WithName("GetWeatherForecast");

app.UseXResultMiddleware();
app.UseXMinimalEndpointRoutes();

app.Run();

internal sealed record WeatherForecast(DateOnly Date, int TemperatureC, string? Summary)
{
	public int TemperatureF => 32 + (int)(TemperatureC / 0.5556);
}

[System.Text.Json.Serialization.JsonSerializable(typeof(WeatherForecast))]
internal sealed partial class WeatherForecastJsonContext : System.Text.Json.Serialization.JsonSerializerContext;

internal sealed class DefaultMinimalEndpoint : MinimalEndpointRoute
{
	static readonly string[] summaries =
	[
		"Freezing", "Bracing", "Chilly", "Cool", "Mild", "Warm", "Balmy", "Hot", "Sweltering", "Scorching"
	];
	public override void AddRoutes(MinimalRouteBuilder app)
	{
		app.MapGet("/weatherforecastMinimal", () =>
		{
#pragma warning disable CA5394 // Do not use insecure randomness
			IAsyncPagedEnumerable<WeatherForecast> forecast = Enumerable.Range(1, 1500).Select(index =>
		new WeatherForecast
		(
			DateOnly.FromDateTime(DateTime.Now.AddDays(index)),
			Random.Shared.Next(-20, 55),
			summaries[Random.Shared.Next(summaries.Length)]
		))
		.AsQueryable()
		.Skip(50)
		.Take(200)
		.ToAsyncPagedEnumerable(PaginationStrategy.None);

#pragma warning restore CA5394 // Do not use insecure randomness
			return Result.Success(forecast);
		})
		.WithName("GetWeatherForecastMinimal")
		.Produces200OK<IAsyncPagedEnumerable<WeatherForecast>>()
		.WithXAsyncPagedSupport<WeatherForecast>();
	}
}
