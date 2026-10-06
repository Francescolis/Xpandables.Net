using System.Security.Cryptography;

namespace Social.Api.Domain;

/// <summary>The stream id of a pair of users: a name-based UUID (RFC 9562 version 5) of the two ids in ascending order,
/// so both orders name the same stream.</summary>
internal static class PairId
{
	private static readonly Guid s_namespace = new("8f4b1e5c-2d7a-5b3e-9c1f-6a0d2e4b7c91");

	public static (Guid Low, Guid High) Order(Guid a, Guid b) => a.CompareTo(b) < 0 ? (a, b) : (b, a);

	public static Guid For(Guid a, Guid b)
	{
		(Guid low, Guid high) = Order(a, b);
		Span<byte> name = stackalloc byte[48];
		_ = s_namespace.TryWriteBytes(name, bigEndian: true, out _);
		_ = low.TryWriteBytes(name[16..], bigEndian: true, out _);
		_ = high.TryWriteBytes(name[32..], bigEndian: true, out _);

		Span<byte> hash = stackalloc byte[20];
#pragma warning disable CA5350 // RFC 9562 defines version 5 on SHA-1; the id names a pair, it protects nothing.
		_ = SHA1.HashData(name, hash);
#pragma warning restore CA5350
		hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
		hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
		return new Guid(hash[..16], bigEndian: true);
	}
}
