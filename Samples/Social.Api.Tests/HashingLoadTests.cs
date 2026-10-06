using System.Net;
using System.Net.Http.Json;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

using Social.Contracts;

namespace Social.Api.Tests;

/// <summary>Hashing a password costs the whole PBKDF2 run and waits for a free core: it must not hold a database
/// connection meanwhile, or concurrent sign-ups exhaust the pool.</summary>
[Collection("api")]
public sealed class HashingLoadTests(ApiFixture api)
{
	[Fact]
	public async Task ConcurrentSignUps_OnAOneConnectionPool_AllSucceed()
	{
		await using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host => host
			.UseSetting("ConnectionStrings:Social", api.ConnectionString + ";Maximum Pool Size=1;Timeout=2")
			.UseSetting("Security:PasswordIterations", "1000000"));
		using HttpClient http = factory.CreateClient();
		RegisterAccountBody[] bodies = [.. Enumerable.Range(0, 12).Select(_ => ApiClient.NewAccount())];

		HttpStatusCode[] registered = await Task.WhenAll(bodies.Select(async body =>
		{
			using HttpResponseMessage response = await http.PostAsJsonAsync("/accounts", body, ContractsJsonContext.Default.RegisterAccountBody);
			return response.StatusCode;
		}));
		HttpStatusCode[] signedIn = await Task.WhenAll(bodies.Select(async body =>
		{
			using HttpResponseMessage response = await http.PostAsJsonAsync(
				"/auth/token", new TokenBody(body.Email, body.Password), ContractsJsonContext.Default.TokenBody);
			return response.StatusCode;
		}));

		Assert.All(registered, status => Assert.Equal(HttpStatusCode.Created, status));
		Assert.All(signedIn, status => Assert.Equal(HttpStatusCode.OK, status));
	}
}
