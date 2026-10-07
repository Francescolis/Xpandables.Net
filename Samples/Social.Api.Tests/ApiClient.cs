using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

using Social.Contracts;

namespace Social.Api.Tests;

/// <summary>Typed calls of the API for the tests; every account is unique per call.</summary>
internal sealed class ApiClient(HttpClient http)
{
	public HttpClient Http { get; } = http;

	public static RegisterAccountBody NewAccount(string? email = null, DateOnly? birthDate = null) => new(
		"user-" + Guid.NewGuid().ToString("N")[..8],
		email ?? $"{Guid.NewGuid():N}@social.test",
		birthDate ?? new DateOnly(1990, 1, 1),
		"correct-horse");

	public Task<HttpResponseMessage> RegisterAsync(RegisterAccountBody body) =>
		Http.PostAsJsonAsync("/accounts", body, ContractsJsonContext.Default.RegisterAccountBody);

	public async Task<(AccountDto Account, string Token)> SignUpAsync()
	{
		RegisterAccountBody body = NewAccount();
		using HttpResponseMessage created = await RegisterAsync(body);
		Assert.Equal(HttpStatusCode.Created, created.StatusCode);
		AccountDto account = (await created.Content.ReadFromJsonAsync(ContractsJsonContext.Default.AccountDto))!;
		using HttpResponseMessage token = await Http.PostAsJsonAsync(
			"/auth/token", new TokenBody(body.Email, body.Password), ContractsJsonContext.Default.TokenBody);
		Assert.Equal(HttpStatusCode.OK, token.StatusCode);
		return (account, (await token.Content.ReadFromJsonAsync(ContractsJsonContext.Default.TokenDto))!.AccessToken);
	}

	public HttpRequestMessage Authorized(HttpMethod method, string path, string token)
	{
		var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
		return request;
	}

	public async Task<HttpStatusCode> SendAsync(HttpMethod method, string path, string token)
	{
		using HttpRequestMessage request = Authorized(method, path, token);
		using HttpResponseMessage response = await Http.SendAsync(request);
		return response.StatusCode;
	}
}
