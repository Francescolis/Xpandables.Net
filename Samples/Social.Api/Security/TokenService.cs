using System.Security.Claims;
using System.Text;

using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using Social.Contracts;

namespace Social.Api.Security;

/// <summary>Issues the HS256 access tokens the JWT bearer handler validates.</summary>
public sealed class TokenService(IOptions<SecurityOptions> options, TimeProvider clock)
{
	private readonly JsonWebTokenHandler _handler = new();
	private readonly SigningCredentials _credentials = new(
		new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.Value.JwtKey)), SecurityAlgorithms.HmacSha256);

	public TokenDto Issue(Guid accountId)
	{
		DateTimeOffset now = clock.GetUtcNow();
		DateTimeOffset expiresAt = now + options.Value.TokenLifetime;
		string token = _handler.CreateToken(new SecurityTokenDescriptor
		{
			Issuer = options.Value.JwtIssuer,
			Subject = new ClaimsIdentity([new Claim(JwtRegisteredClaimNames.Sub, accountId.ToString())]),
			Expires = expiresAt.UtcDateTime,
			IssuedAt = now.UtcDateTime,
			NotBefore = now.UtcDateTime,
			SigningCredentials = _credentials,
		});
		return new TokenDto(token, expiresAt);
	}
}
