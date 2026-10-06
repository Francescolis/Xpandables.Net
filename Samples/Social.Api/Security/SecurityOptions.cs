using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.Options;

namespace Social.Api.Security;

/// <summary>Section <c>Security</c>.</summary>
public sealed class SecurityOptions
{
	[Range(1, 10_000_000)]
	public int PasswordIterations { get; set; } = System.TextCryptography.DefaultPasswordIterations;

	[Required, StringLength(512, MinimumLength = 32)]
	public string JwtKey { get; set; } = string.Empty;

	public string JwtIssuer { get; set; } = "social";

	public TimeSpan TokenLifetime { get; set; } = TimeSpan.FromHours(1);
}

/// <summary>Validates <see cref="SecurityOptions"/> with generated code (no reflection, AOT-safe).</summary>
[OptionsValidator]
public sealed partial class SecurityOptionsValidator : IValidateOptions<SecurityOptions>;
