using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace AspNetCore.Benchmarks;

public sealed record User(int Id, string Name, string Email);

/// <summary>The body of a creation, validated by both sides: ASP.NET Core's validation on the native side, the validator
/// the generator emits for it (an <see cref="IRequiresValidation"/> with DataAnnotations rules) on the library side.</summary>
public sealed record CreateUser : IRequiresValidation
{
	[Required, StringLength(50)]
	public string? Name { get; init; }

	[Required, EmailAddress]
	public string? Email { get; init; }
}

[JsonSerializable(typeof(User))]
[JsonSerializable(typeof(IAsyncEnumerable<User>))]
[JsonSerializable(typeof(CreateUser))]
[JsonSerializable(typeof(ProblemDetails))]
[JsonSerializable(typeof(HttpValidationProblemDetails))]
public sealed partial class BenchJsonContext : JsonSerializerContext;

internal static class Users
{
	internal static User Get(int id) => new(id, "Jane", "jane@example.com");

	internal static readonly byte[] ValidBody = """{"name":"Jane","email":"jane@example.com"}"""u8.ToArray();
	internal static readonly byte[] InvalidBody = """{"name":"","email":"not an email"}"""u8.ToArray();
}
