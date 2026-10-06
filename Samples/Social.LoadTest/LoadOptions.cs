using System.Globalization;

namespace Social.LoadTest;

internal sealed record LoadOptions(Uri Api, string Database, int[] Steps, string Reports, int Seed)
{
	public static LoadOptions FromEnvironment() => new(
		new Uri(Environment.GetEnvironmentVariable("API_URL") ?? "http://localhost:8088/"),
		Environment.GetEnvironmentVariable("DB_CONNECTION") ?? "Host=localhost;Database=social;Username=social;Password=social",
		[.. (Environment.GetEnvironmentVariable("STEPS") ?? "100,1000,5000,10000").Split(',').Select(step => int.Parse(step, CultureInfo.InvariantCulture))],
		Environment.GetEnvironmentVariable("REPORTS") ?? "reports",
		int.Parse(Environment.GetEnvironmentVariable("SEED") ?? "42", CultureInfo.InvariantCulture));
}
