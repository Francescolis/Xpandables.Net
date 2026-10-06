using System.Rests;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using Social.LoadTest;

LoadOptions options = LoadOptions.FromEnvironment();
using var stop = new CancellationTokenSource(TimeSpan.FromHours(3));

var services = new ServiceCollection();
services.AddSingleton(new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = LoadJsonContext.Default });
services.AddXJsonSerializerContext();
services.AddXRestRequestComposers();
services.AddXRestResponseComposers();
services.ConfigureXRestClientOptions(o =>
{
	// 10 000 simultaneous sign-ups wait for 20 000 PBKDF2 runs: minutes on a few cores.
	o.Timeout = TimeSpan.FromMinutes(10);
	o.EnableLogging = false;
});
services
	.AddXRestClient((_, http) =>
	{
		http.BaseAddress = options.Api;
		http.Timeout = TimeSpan.FromMinutes(11);
	})
	.UseSocketsHttpHandler((handler, _) =>
	{
		handler.MaxConnectionsPerServer = 1024;
		handler.PooledConnectionLifetime = TimeSpan.FromMinutes(5);
		handler.ConnectTimeout = TimeSpan.FromSeconds(15);
	})
	.RemoveAllLoggers();
await using ServiceProvider provider = services.BuildServiceProvider();
IRestClient rest = provider.GetRequiredService<IRestClient>();

if (!await WaitForHealthAsync(options.Api, stop.Token))
{
	Console.Error.WriteLine("The API is not healthy.");
	return 2;
}

var results = new List<StepResult>();
foreach (int users in options.Steps)
{
	await Database.ResetAsync(options.Database, stop.Token);
	Console.WriteLine($"Step {users} users...");
	long stepStart = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
	(Metrics metrics, Ledger ledger, VirtualUser[] registered, TimeSpan elapsed) = await new Journey(rest, options.Seed).RunAsync(users, stop.Token);
	TimeSpan drainLimit = TimeSpan.FromMinutes(10);
	TimeSpan drained = await Database.WaitForOutboxAsync(options.Database, drainLimit, stop.Token);
	var verification = new Metrics();
	List<string> violations = await new Verifier(new SocialClient(rest, verification)).VerifyAsync(registered, ledger, stop.Token);
	violations.AddRange(verification.Failures);
	if (drained >= drainLimit)
	{
		violations.Add($"outbox not drained after {drainLimit.TotalMinutes:F0} minutes");
	}

	(double p50, double p95) = await Database.DeliveryAsync(options.Database, stop.Token);
	// Read by the run script, which reports the API's CPU and memory per step.
	Console.WriteLine($"STEP {users} {stepStart} {DateTimeOffset.UtcNow.ToUnixTimeSeconds()}");
	var step = new StepResult(users, elapsed, metrics.Snapshot(), metrics.Requests, metrics.Retries, metrics.UnexpectedCount, metrics.Failures, violations, drained, p50, p95);
	results.Add(step);
	Console.WriteLine($"  {step.Requests} requests in {elapsed.TotalSeconds:F1} s, outbox drained in {drained.TotalSeconds:F1} s, {step.Unexpected} unexpected, {violations.Count} violations");
}

string environment = $"API {options.Api}, {Environment.ProcessorCount} client cores, seed {options.Seed}, password iterations from the API configuration.";
Directory.CreateDirectory(options.Reports);
string file = Path.Combine(options.Reports, $"{DateTimeOffset.UtcNow:yyyyMMdd-HHmm}.md");
await File.WriteAllTextAsync(file, Report.Markdown(results, environment), stop.Token);
Console.WriteLine($"Report: {file}");

return results.Any(step => step.Unexpected > 0 || step.Violations.Count > 0) ? 1 : 0;

static async Task<bool> WaitForHealthAsync(Uri api, CancellationToken cancellationToken)
{
	using var http = new HttpClient { BaseAddress = api };
	for (int attempt = 0; attempt < 60; attempt++)
	{
		try
		{
			using HttpResponseMessage health = await http.GetAsync(new Uri("/health", UriKind.Relative), cancellationToken);
			if (health.IsSuccessStatusCode)
			{
				return true;
			}
		}
		catch (HttpRequestException)
		{
		}

		await Task.Delay(1000, cancellationToken);
	}

	return false;
}
