namespace Social.Api.Features;

internal static class Emails
{
	/// <summary>The stored form of an e-mail: trimmed and lower-cased, so the unique index is case-insensitive.</summary>
	public static string Normalize(string email) => email.Trim().ToLowerInvariant();
}
