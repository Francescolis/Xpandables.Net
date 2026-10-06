namespace Social.Contracts;

/// <summary>The body of <c>POST /accounts</c>.</summary>
public sealed record RegisterAccountBody(string Name, string Email, DateOnly BirthDate, string Password);

/// <summary>An account as its owner sees it.</summary>
public sealed record AccountDto(Guid Id, string Name, string Email, DateOnly BirthDate);

/// <summary>The body of <c>POST /auth/token</c>.</summary>
public sealed record TokenBody(string Email, string Password);

/// <summary>An access token and when it expires.</summary>
public sealed record TokenDto(string AccessToken, DateTimeOffset ExpiresAt);
