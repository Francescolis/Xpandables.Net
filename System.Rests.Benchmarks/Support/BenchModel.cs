using System.Text.Json.Serialization;

namespace System.Rests.Benchmarks;

public sealed record User(int Id, string Name, string Email);

public sealed record ProblemDetailsBody(string Title, int Status, string Detail);

[RestGet("/users/{id}", Location = RestSettings.Location.Path)]
public sealed partial record GetUserRequest(int Id) : IRestRequestResult<User>, IRestPathString
{
	public IDictionary<string, string> GetPathString() =>
		new Dictionary<string, string> { ["id"] = Id.ToString(Globalization.CultureInfo.InvariantCulture) };
}

[RestGet("/users")]
public sealed partial record ListUsersRequest(int Page, int PageSize) : IRestRequestResult<User[]>, IRestQueryString
{
	public IDictionary<string, string?>? GetQueryString() => new Dictionary<string, string?>
	{
		["page"] = Page.ToString(Globalization.CultureInfo.InvariantCulture),
		["pageSize"] = PageSize.ToString(Globalization.CultureInfo.InvariantCulture),
	};
}

[RestPost("/users", IsSecured = false)]
public sealed partial record CreateUserRequest(string Name, string Email) : IRestRequestResult<User>, IRestString;

[RestGet("/stream")]
public sealed partial record StreamUsersRequest : IRestRequestStream<User>;

[RestGet("/missing")]
public sealed partial record MissingUserRequest : IRestRequestResult<User>;

[JsonSerializable(typeof(User))]
[JsonSerializable(typeof(User[]))]
[JsonSerializable(typeof(CreateUserRequest))]
[JsonSerializable(typeof(PutItemRequest))]
[JsonSerializable(typeof(ProblemDetailsBody))]
[JsonSerializable(typeof(string))]
public sealed partial class BenchJsonContext : JsonSerializerContext;
