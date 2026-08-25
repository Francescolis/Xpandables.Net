using System.Collections;

namespace System.Net.Tests;

/// <summary>
/// Pins the case-insensitivity of <see cref="ElementCollection"/> key lookups.
/// <para>
/// The collection's primary cargo is HTTP header entries, whose names are case-insensitive by
/// RFC 9110 — and the transport exercises that liberty. Kestrel echoes the casing the server
/// wrote, so an Ordinal index looked correct in development; any Go-based reverse proxy (Caddy,
/// Traefik) then canonicalises <c>ReturnToken</c> to <c>Returntoken</c> on HTTP/1.1 and HTTP/2
/// lowercases every name outright. With an Ordinal index the client's
/// <c>Headers[Keys.ReturnToken]</c> answered <c>null</c> on responses that carried the header —
/// a production registration flow dead-ended on "invalid server response" in production while
/// passing everywhere the proxy was absent.
/// </para>
/// </summary>
public sealed class ElementCollectionCaseInsensitivityTests
{
	[Theory]
	[InlineData("Returntoken")] // Go net/http canonical form, one capital
	[InlineData("returntoken")] // HTTP/2 wire form, all lowercase
	[InlineData("RETURNTOKEN")]
	public void Indexer_finds_a_key_whatever_the_casing(string lookup)
	{
		ElementCollection collection = [];
		collection.Add("ReturnToken", "token-value");

		Assert.NotNull(collection[lookup]);
		Assert.Equal("token-value", collection[lookup]!.Values.ToString());
	}

	[Fact]
	public void TryGetEntry_finds_a_key_whatever_the_casing()
	{
		ElementCollection collection = [];
		collection.Add("UserId", "01a03a1f");

		Assert.True(collection.TryGetEntry("userid", out ElementEntry? entry));
		Assert.Equal("01a03a1f", entry!.Values.ToString());
	}

	[Fact]
	public void Add_merges_keys_differing_only_in_case_instead_of_duplicating()
	{
		// The index is what Add() merges through, so case-insensitive lookups imply this: a
		// collection can never hold two entries whose keys differ only in case. That in turn is
		// what keeps the ToDictionary conversions (which stay Ordinal) collision-free.
		ElementCollection collection = [];
		collection.Add("Status", "PENDING");
		collection.Add("status", "ACTIVATED");

		Assert.Equal(1, collection.Count);
		Assert.Equal("PENDING,ACTIVATED", collection["Status"]!.Values.ToString());
	}

	[Fact]
	public void First_writer_keeps_its_casing()
	{
		ElementCollection collection = [];
		collection.Add("ReturnToken", "value");
		collection.Add("returntoken", "other");

		ElementEntry entry = Assert.Single(collection);
		Assert.Equal("ReturnToken", entry.Key);
	}
}
