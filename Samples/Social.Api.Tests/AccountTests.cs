using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Social.Contracts;

namespace Social.Api.Tests;

[Collection("api")]
public sealed class AccountTests(ApiFixture api)
{
	private readonly ApiClient _client = new(api.CreateClient());

	[Fact]
	public async Task Register_Returns201_WithLocationAndTheAccount()
	{
		RegisterAccountBody body = ApiClient.NewAccount();

		using HttpResponseMessage response = await _client.RegisterAsync(body);

		Assert.Equal(HttpStatusCode.Created, response.StatusCode);
		AccountDto account = (await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.AccountDto))!;
		Assert.Equal(body.Email, account.Email);
		Assert.Equal($"/accounts/{account.Id}", response.Headers.Location!.OriginalString);
	}

	[Fact]
	public async Task Register_SameEmailAnyCaseAndSpaces_Is409()
	{
		string email = $"{Guid.NewGuid():N}@Social.Test";
		using HttpResponseMessage first = await _client.RegisterAsync(ApiClient.NewAccount(email: email));
		Assert.Equal(HttpStatusCode.Created, first.StatusCode);

		using HttpResponseMessage second = await _client.RegisterAsync(ApiClient.NewAccount(email: "  " + email.ToUpperInvariant() + " "));

		Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
	}

	[Fact]
	public async Task Register_Eighteen_Today_IsAccepted_Tomorrow_IsRefused()
	{
		// The API reads its own clock: never straddle midnight UTC between the two.
		if (DateTime.UtcNow.TimeOfDay > TimeSpan.FromHours(24) - TimeSpan.FromSeconds(30))
		{
			await Task.Delay(TimeSpan.FromSeconds(31));
		}

		DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);

		using HttpResponseMessage adult = await _client.RegisterAsync(ApiClient.NewAccount(birthDate: today.AddYears(-18)));
		using HttpResponseMessage minor = await _client.RegisterAsync(ApiClient.NewAccount(birthDate: today.AddYears(-18).AddDays(1)));

		Assert.Equal(HttpStatusCode.Created, adult.StatusCode);
		Assert.Equal(HttpStatusCode.BadRequest, minor.StatusCode);
		using JsonDocument problem = JsonDocument.Parse(await minor.Content.ReadAsStringAsync());
		Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("BirthDate", out _));
	}

	[Theory]
	[InlineData("", "a@b.co", "correct-horse")]
	[InlineData("Ada", "not-an-email", "correct-horse")]
	[InlineData("Ada", "a@b.co", "short")]
	[InlineData("   ", "a@b.co", "correct-horse")]
	public async Task Register_InvalidFields_Is400(string name, string email, string password)
	{
		using HttpResponseMessage response = await _client.RegisterAsync(
			new RegisterAccountBody(name, email, new DateOnly(1990, 1, 1), password));

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
	}

	[Fact]
	public async Task Register_SameEmailConcurrently_OneCreated_OthersConflict()
	{
		string email = $"{Guid.NewGuid():N}@social.test";

		HttpStatusCode[] statuses = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
		{
			using HttpResponseMessage response = await _client.RegisterAsync(ApiClient.NewAccount(email: email));
			return response.StatusCode;
		}));

		Assert.Single(statuses, status => status == HttpStatusCode.Created);
		Assert.All(statuses.Where(status => status != HttpStatusCode.Created), status => Assert.Equal(HttpStatusCode.Conflict, status));
	}

	[Fact]
	public async Task Token_WrongPassword_Is401()
	{
		RegisterAccountBody body = ApiClient.NewAccount();
		using HttpResponseMessage created = await _client.RegisterAsync(body);

		using HttpResponseMessage token = await _client.Http.PostAsJsonAsync(
			"/auth/token", new TokenBody(body.Email, "wrong-password"), ContractsJsonContext.Default.TokenBody);

		Assert.Equal(HttpStatusCode.Unauthorized, token.StatusCode);
	}

	[Fact]
	public async Task Me_WithToken_ReturnsTheAccount_WithoutToken_Is401()
	{
		(AccountDto account, string token) = await _client.SignUpAsync();

		using HttpRequestMessage request = _client.Authorized(HttpMethod.Get, "/me", token);
		using HttpResponseMessage me = await _client.Http.SendAsync(request);
		using HttpResponseMessage anonymous = await _client.Http.GetAsync(new Uri("/me", UriKind.Relative));

		Assert.Equal(account, await me.Content.ReadFromJsonAsync(ContractsJsonContext.Default.AccountDto));
		Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
	}
}
