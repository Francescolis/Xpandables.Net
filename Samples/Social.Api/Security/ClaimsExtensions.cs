using System.Security.Claims;

namespace Social.Api.Security;

internal static class ClaimsExtensions
{
	/// <summary>The account id of an authenticated caller (claim <c>sub</c>; inbound claims are not mapped).</summary>
	public static Guid CallerId(this ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue("sub")!);
}
