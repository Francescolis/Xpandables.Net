# Social AOT Sample Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Native AOT minimal API (accounts, friendships, blocks, notifications, JWT) built on the local Xpandables 10.1.0 packages, and a stepped load test up to 10 000 users that gates on correctness.

**Architecture:** `Samples/` is isolated from the library build (own props, packages, nuget.config) and consumes the re-packed `C:\Users\Kamersoft\Software\Nugets\Xpandables.*.10.1.0.nupkg`. Accounts and friendships are event-sourced aggregates (System.Events on PostgreSQL); domain event consumers keep read tables (System.Data) in the append's transaction and queue notification integration events (outbox → hosted scheduler → inbox consumer). Endpoints are generated `IMinimalEndpointRoute`s sending mediator requests; the load client drives the API through System.Rests and verifies invariants.

**Tech Stack:** .NET 10 (SDK 10.0.401), ASP.NET Core minimal API (`CreateSlimBuilder`, Native AOT linux-x64), Xpandables 10.1.0 (Net, Validations, Handlers, Events, Data, AsyncPaged, AspNetCore.Net, AspNetCore.AsyncPaged, Rests, Generators), Npgsql 10.0.3, PostgreSQL 17, JwtBearer 10.0.12, xUnit 2.9.3, Testcontainers.PostgreSql 4.15.0, Docker Compose.

**Spec:** `docs/superpowers/specs/2026-10-06-social-aot-sample-design.md`

**API references (read before coding a task that touches them):** the cheat sheets written for this plan, copied into the repo in Task 1 as `Samples/docs/api-events.md`, `api-data.md`, `api-web.md`, `api-rests.md`.

## Global Constraints

- Everything new lives under `Samples/`; nothing under `Samples/` is part of `Xpandables.Net.slnx`; no library file changes.
- Samples reference the Xpandables packages `10.1.0` from `C:\Users\Kamersoft\Software\Nugets` (re-packed in Task 1), never the library projects.
- `Samples/Directory.Build.props`, `Directory.Build.targets`, `Directory.Packages.props` and `nuget.config` isolate the samples from the root ones.
- Build, test and publish only in Docker (`mcr.microsoft.com/dotnet/sdk:10.0`, SDK 10.0.401): Smart App Control blocks locally built DLLs on the host.
- `Social.Api` publishes Native AOT for linux-x64 with zero `IL2xxx`, `IL3xxx` and generator (`X??nnn`) warnings.
- Name 1–100 characters; e-mail valid, unique case-insensitively (stored lower-cased, trimmed); age ≥ 18 by the API's `TimeProvider`; password ≥ 8 characters.
- JWT HS256, 1 hour, `sub` = account id; a deleted account's token gets 401 from the next request (in-memory set, single instance).
- Passwords: `TextCryptography.HashPassword(password, Security:PasswordIterations)` (default `TextCryptography.DefaultPasswordIterations`), hashing and verification behind a `SemaphoreSlim(Environment.ProcessorCount)`.
- Every failure is problem details; 500 is never expected; a concurrency conflict is 409 with `Retry-After: 0` and extension `retryable: "true"`.
- Load steps 100, 1 000, 5 000, 10 000 on an emptied database; exit code non-zero on any 5xx, wrong answer or broken invariant; latency reported, not gated.
- Code style: tabs, file-scoped namespaces, `_camelCase` instance fields, `s_camelCase` static fields, no history wording in comments.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. Two requests on the same pair at the same time (A→B twice, A→B and B→A, accept racing cancel): never a 500, never two pending requests, the loser gets a rule 409 or a retryable 409 — test in Task 6.
2. E-mail case and spaces (`Ada@X.com ` vs `ada@x.com`): one account, the second registration 409 — test in Task 5.
3. Birthday boundary: 18 years old today is accepted, 18 tomorrow is refused — test in Task 5.
4. Acting on yourself (request, block, end, get yourself as a friend) is 400, and acting on an unknown or deleted user is 404 — tests in Tasks 6 and 8.
5. Paging inputs out of range (`pageSize` 0 or 101, `after` past the end): 400 for the size, an empty last page for the cursor — test in Task 7.

---

## File Structure

```
Samples/
  Directory.Build.props            isolation: TFM, nullable, no packing, own packages folder
  Directory.Build.targets          empty boundary
  Directory.Packages.props         central versions (Xpandables 10.1.0, Npgsql, JwtBearer, test packages)
  nuget.config                     Xpandables.* from ../../Nugets, the rest from nuget.org
  nuget.docker.config              same mapping for image builds (/nugets)
  Social.slnx                      the five sample projects
  README.md                        how to pack, test, publish and run
  docs/api-*.md                    library cheat sheets (copied)
  build/pack.sh                    re-packs the libraries into ../Nugets and clears Samples/.packages
  build/test.sh                    builds and tests Social.slnx in the SDK container (Docker socket for Testcontainers)
  build/aot.sh                     publishes Social.Api Native AOT and gates on warnings
  build/run.sh                     docker compose run of the load test, docker stats sampling
  docker-compose.yml               db, api, loadtest
  reports/                         load test reports (markdown)
  Social.Contracts/                DTOs, notification kinds, ContractsJsonContext
  Social.Api/
    Program.cs                     bootstrap
    SocialJsonContext.cs           HTTP + event JSON metadata
    Domain/PairId.cs               name-based GUID of a pair
    Domain/AccountEvents.cs        AccountRegistered, AccountDeleted
    Domain/UserAccount.cs          account aggregate
    Domain/FriendshipEvents.cs     friendship domain events
    Domain/Friendship.cs           friendship aggregate (state context, snapshots)
    Domain/FriendshipStates.cs     NoneState, RequestedState, FriendsState
    Domain/FriendshipError.cs      rule outcomes
    Persistence/Rows.cs            [DataRecord] read rows
    Persistence/Schema.cs          read-table DDL + event scripts at startup
    Security/SecurityOptions.cs, PasswordHasher.cs, TokenService.cs, DeletedAccounts.cs, ClaimsExtensions.cs
    Notifications/NotificationRaised.cs, NotificationWriter.cs
    Projections/AccountProjection.cs, FriendshipProjection.cs, Names.cs
    Features/Accounts/*.cs         RegisterAccount, IssueToken, GetMe, DeleteAccount (+ handlers, routes)
    Features/Friendships/*.cs      FriendshipCommand (+ handler, routes, result mapping)
    Features/Queries/*.cs          ListUsers, GetUser, ListFriends, ListFriendRequests, ListNotifications, MarkNotificationsRead (+ routes)
    Features/HealthRoutes.cs, DatabaseHealthCheck.cs
    Validation/MinimumAgeAttribute.cs
    Dockerfile
  Social.Api.Tests/                xUnit: domain unit tests + API tests on PostgreSQL (Testcontainers)
  Social.LoadTest/
    Program.cs, Requests.cs, SocialClient.cs, Metrics.cs, Ledger.cs, Journey.cs, Verifier.cs, Report.cs, LoadJsonContext.cs, Database.cs
    Dockerfile
  Social.LoadTest.Tests/           xUnit: metrics, ledger expectations
```

---

### Task 1: Isolated samples folder consuming the local packages

**Files:**
- Create: `Samples/Directory.Build.props`, `Samples/Directory.Build.targets`, `Samples/Directory.Packages.props`, `Samples/nuget.config`, `Samples/nuget.docker.config`, `Samples/Social.slnx`
- Create: `Samples/build/pack.sh`, `Samples/build/test.sh`
- Create: `Samples/Social.Contracts/Social.Contracts.csproj`, `Samples/Social.Api/Social.Api.csproj`, `Samples/Social.Api/Program.cs` (placeholder host), `Samples/Social.Api.Tests/Social.Api.Tests.csproj`, `Samples/Social.Api.Tests/PackageConsumptionTests.cs`, `Samples/Social.LoadTest/Social.LoadTest.csproj`, `Samples/Social.LoadTest/Program.cs`, `Samples/Social.LoadTest.Tests/Social.LoadTest.Tests.csproj`
- Create: `Samples/docs/api-events.md`, `api-data.md`, `api-web.md`, `api-rests.md` (copy from the session scratchpad)
- Modify: `.gitignore` (append `Samples/.packages/`)

**Interfaces:**
- Produces: a buildable `Samples/Social.slnx`; `build/test.sh [filter]` runs every sample test project in the container; `Social.Api` assembly name `Social.Api` (generated methods `AddXSocialApiValidators`, `AddXSocialApiHandlers`, `AddXSocialApiEventConsumers`).

- [ ] **Step 1: Re-pack the libraries into the local feed**

Create `Samples/build/pack.sh`:

```bash
#!/usr/bin/env bash
# Re-packs every Xpandables library (Release) into C:\Users\Kamersoft\Software\Nugets and clears the samples' package
# folder, so the samples restore the bits just packed (the version stays 10.1.0).
set -euo pipefail
cd "$(dirname "$0")/../.."
MSYS_NO_PATHCONV=1 docker run --rm \
  -v "C:/Users/Kamersoft/Software/Xpandables.Net:/src" -v "C:/Users/Kamersoft/Software/Nugets:/nugets" \
  -v xnet-nuget:/root/.nuget/packages -v xnet-art-pack:/artifacts -w /src mcr.microsoft.com/dotnet/sdk:10.0 \
  dotnet pack Xpandables.Net.slnx -c Release -o /nugets -p:GeneratePackageOnBuild=false --artifacts-path /artifacts
rm -rf Samples/.packages
ls -la /c/Users/Kamersoft/Software/Nugets | grep 10.1.0
```

Run: `bash Samples/build/pack.sh`
Expected: the listing shows `Xpandables.Net.10.1.0.nupkg`, `Xpandables.AspNetCore.Net.10.1.0.nupkg`, `Xpandables.Rests.10.1.0.nupkg`, … all dated today.

- [ ] **Step 2: Write the isolation files**

`Samples/Directory.Build.props`:

```xml
<Project>

  <!-- The samples consume the Xpandables packages as an application does: none of the library settings of the root
       Directory.Build.props apply here (no signing, no packing, no library analyzers). -->
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
    <IsPackable>false</IsPackable>
    <GeneratePackageOnBuild>false</GeneratePackageOnBuild>
    <InvariantGlobalization>true</InvariantGlobalization>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <!-- Own package folder: a re-packed 10.1.0 is never shadowed by an earlier copy of the same version. -->
    <RestorePackagesPath>$(MSBuildThisFileDirectory).packages</RestorePackagesPath>
  </PropertyGroup>

</Project>
```

`Samples/Directory.Build.targets`:

```xml
<Project />
```

`Samples/Directory.Packages.props`:

```xml
<Project>

  <PropertyGroup>
    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
  </PropertyGroup>

  <ItemGroup>
    <PackageVersion Include="Xpandables.AspNetCore.Net" Version="10.1.0" />
    <PackageVersion Include="Xpandables.AspNetCore.AsyncPaged" Version="10.1.0" />
    <PackageVersion Include="Xpandables.Rests" Version="10.1.0" />
    <PackageVersion Include="Npgsql" Version="10.0.3" />
    <PackageVersion Include="Microsoft.AspNetCore.Authentication.JwtBearer" Version="10.0.12" />
    <PackageVersion Include="Microsoft.AspNetCore.Mvc.Testing" Version="10.0.12" />
    <PackageVersion Include="Microsoft.Extensions.TimeProvider.Testing" Version="10.10.0" />
    <PackageVersion Include="Microsoft.NET.Test.Sdk" Version="18.10.1" />
    <PackageVersion Include="Testcontainers.PostgreSql" Version="4.15.0" />
    <PackageVersion Include="xunit" Version="2.9.3" />
    <PackageVersion Include="xunit.runner.visualstudio" Version="4.0.0" />
  </ItemGroup>

</Project>
```

`Samples/nuget.config`:

```xml
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
    <add key="xpandables-local" value="../../Nugets" />
  </packageSources>
  <packageSourceMapping>
    <clear />
    <packageSource key="xpandables-local">
      <package pattern="Xpandables.*" />
    </packageSource>
    <packageSource key="nuget.org">
      <package pattern="*" />
    </packageSource>
  </packageSourceMapping>
</configuration>
```

`Samples/nuget.docker.config` (image builds copy the packages to `/nugets`):

```xml
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
    <add key="xpandables-local" value="/nugets" />
  </packageSources>
  <packageSourceMapping>
    <clear />
    <packageSource key="xpandables-local">
      <package pattern="Xpandables.*" />
    </packageSource>
    <packageSource key="nuget.org">
      <package pattern="*" />
    </packageSource>
  </packageSourceMapping>
</configuration>
```

Append to the root `.gitignore`:

```
# Samples package folder (restored from the local Xpandables packages)
Samples/.packages/
```

- [ ] **Step 3: Create the five projects and the solution**

`Samples/Social.Contracts/Social.Contracts.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <IsAotCompatible>true</IsAotCompatible>
  </PropertyGroup>

</Project>
```

`Samples/Social.Api/Social.Api.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk.Web">

  <PropertyGroup>
    <PublishAot>true</PublishAot>
    <TrimmerSingleWarn>false</TrimmerSingleWarn>
    <EnableAotAnalyzer>true</EnableAotAnalyzer>
    <EnableTrimAnalyzer>true</EnableTrimAnalyzer>
    <UserSecretsId>social-api</UserSecretsId>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Xpandables.AspNetCore.Net" />
    <PackageReference Include="Xpandables.AspNetCore.AsyncPaged" />
    <PackageReference Include="Npgsql" />
    <PackageReference Include="Microsoft.AspNetCore.Authentication.JwtBearer" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\Social.Contracts\Social.Contracts.csproj" />
  </ItemGroup>

  <ItemGroup>
    <InternalsVisibleTo Include="Social.Api.Tests" />
  </ItemGroup>

</Project>
```

`Samples/Social.Api/Program.cs` (placeholder, replaced in Task 4):

```csharp
WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(args);
builder.Services.AddXSocialApiValidators();
WebApplication app = builder.Build();
await app.RunAsync().ConfigureAwait(false);

public partial class Program;
```

`Samples/Social.Api.Tests/Social.Api.Tests.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" />
    <PackageReference Include="xunit" />
    <PackageReference Include="xunit.runner.visualstudio">
      <PrivateAssets>all</PrivateAssets>
      <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
    </PackageReference>
    <PackageReference Include="Microsoft.AspNetCore.Mvc.Testing" />
    <PackageReference Include="Microsoft.Extensions.TimeProvider.Testing" />
    <PackageReference Include="Testcontainers.PostgreSql" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\Social.Api\Social.Api.csproj" />
  </ItemGroup>

  <ItemGroup>
    <Using Include="Xunit" />
  </ItemGroup>

</Project>
```

`Samples/Social.LoadTest/Social.LoadTest.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ServerGarbageCollection>true</ServerGarbageCollection>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Xpandables.Rests" />
    <PackageReference Include="Npgsql" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\Social.Contracts\Social.Contracts.csproj" />
  </ItemGroup>

  <ItemGroup>
    <InternalsVisibleTo Include="Social.LoadTest.Tests" />
  </ItemGroup>

</Project>
```

`Samples/Social.LoadTest/Program.cs` (placeholder, replaced in Task 10):

```csharp
Console.WriteLine("Social load test");
```

`Samples/Social.LoadTest.Tests/Social.LoadTest.Tests.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" />
    <PackageReference Include="xunit" />
    <PackageReference Include="xunit.runner.visualstudio">
      <PrivateAssets>all</PrivateAssets>
      <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
    </PackageReference>
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\Social.LoadTest\Social.LoadTest.csproj" />
  </ItemGroup>

  <ItemGroup>
    <Using Include="Xunit" />
  </ItemGroup>

</Project>
```

`Samples/Social.slnx`:

```xml
<Solution>
  <Project Path="Social.Contracts/Social.Contracts.csproj" />
  <Project Path="Social.Api/Social.Api.csproj" />
  <Project Path="Social.Api.Tests/Social.Api.Tests.csproj" />
  <Project Path="Social.LoadTest/Social.LoadTest.csproj" />
  <Project Path="Social.LoadTest.Tests/Social.LoadTest.Tests.csproj" />
</Solution>
```

- [ ] **Step 4: Write the test runner script**

`Samples/build/test.sh`:

```bash
#!/usr/bin/env bash
# Builds and tests the samples in the SDK container. The parent folder is mounted so ../../Nugets resolves; the Docker
# socket lets Testcontainers start PostgreSQL next to the container.
# Usage: bash Samples/build/test.sh [test filter]
set -uo pipefail
FILTER=""; [ -n "${1:-}" ] && FILTER="--filter \"$1\""
MSYS_NO_PATHCONV=1 docker run --rm \
  -v //var/run/docker.sock:/var/run/docker.sock -e TESTCONTAINERS_HOST_OVERRIDE=host.docker.internal \
  --add-host=host.docker.internal:host-gateway \
  -v "C:/Users/Kamersoft/Software:/work" -v xnet-art-samples:/artifacts -w /work/Xpandables.Net/Samples \
  mcr.microsoft.com/dotnet/sdk:10.0 bash -c "
dotnet test Social.slnx -c Release --artifacts-path /artifacts $FILTER > /work/Xpandables.Net/Samples/.test.log 2>&1; rc=\$?
grep -E 'error [A-Z]+[0-9]+|warning [A-Z]+[0-9]+|\[FAIL\]|Passed!|Failed!' /work/Xpandables.Net/Samples/.test.log | sort -u | tail -40
exit \$rc"
```

Append `Samples/.test.log` to the root `.gitignore`.

- [ ] **Step 5: Write the failing package consumption test**

`Samples/Social.Api.Tests/PackageConsumptionTests.cs`:

```csharp
using System.Reflection;

namespace Social.Api.Tests;

/// <summary>The samples run on the packed 10.1.0 libraries, with the generators delivered by the packages.</summary>
public sealed class PackageConsumptionTests
{
	[Theory]
	[InlineData("Xpandables.Net")]
	[InlineData("Xpandables.AspNetCore.Net")]
	[InlineData("Xpandables.Events")]
	public void Library_IsTheReleasePackage(string assemblyName)
	{
		Assembly assembly = Assembly.Load(assemblyName);

		Assert.Equal(new Version(10, 1, 0, 0), assembly.GetName().Version);
	}

	[Fact]
	public void PasswordIterations_AreSettable_InThePackedLibrary() =>
		Assert.Equal(600_000, System.TextCryptography.DefaultPasswordIterations);
}
```

- [ ] **Step 6: Run the tests**

Run: `bash Samples/build/test.sh`
Expected first run (before Step 1 was done or with stale packages): build error `CS0117: 'TextCryptography' does not contain a definition for 'DefaultPasswordIterations'`. After Step 1: `Passed! - Failed: 0, Passed: 4`. The build itself proves the generator ran: `AddXSocialApiValidators` exists only when Xpandables.Generators is delivered by the packages.

- [ ] **Step 7: Copy the API cheat sheets and commit**

```bash
mkdir -p Samples/docs
cp "$TEMP/claude/C--Users-Kamersoft-Software-Xpandables-Net/ec292430-d9e3-44e5-a8bc-700fdba32236/scratchpad/api-"{events,data,web,rests}.md Samples/docs/
git add Samples .gitignore
git commit -m "Samples: an isolated folder consuming the local Xpandables 10.1.0 packages, with the generators they deliver

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 2: Contracts

**Files:**
- Create: `Samples/Social.Contracts/Accounts.cs`, `Samples/Social.Contracts/Social.cs`, `Samples/Social.Contracts/NotificationKinds.cs`, `Samples/Social.Contracts/ContractsJsonContext.cs`
- Test: `Samples/Social.Api.Tests/ContractsTests.cs`

**Interfaces:**
- Produces (namespace `Social.Contracts`):
  - `public sealed record RegisterAccountBody(string Name, string Email, DateOnly BirthDate, string Password);`
  - `public sealed record AccountDto(Guid Id, string Name, string Email, DateOnly BirthDate);`
  - `public sealed record TokenBody(string Email, string Password);`
  - `public sealed record TokenDto(string AccessToken, DateTimeOffset ExpiresAt);`
  - `public sealed record UserDto(Guid Id, string Name);`
  - `public sealed record FriendDto(Guid Id, string Name, DateTimeOffset Since);`
  - `public sealed record FriendRequestDto(Guid UserId, string Name, string Direction, DateTimeOffset RequestedOn);` (`Direction` is `FriendRequestDirections.Incoming` or `.Outgoing`)
  - `public sealed record NotificationDto(Guid Id, string Kind, Guid OtherUserId, string OtherUserName, DateTimeOffset OccurredOn, DateTimeOffset? ReadOn);`
  - `public static class NotificationKinds { FriendRequestReceived, FriendRequestAccepted, FriendshipEnded, FriendAccountDeleted }` (string constants)
  - `public static class FriendRequestDirections { Incoming = "incoming", Outgoing = "outgoing" }`
  - `public sealed partial class ContractsJsonContext : JsonSerializerContext` (Web defaults)

- [ ] **Step 1: Write the failing round-trip test**

`Samples/Social.Api.Tests/ContractsTests.cs`:

```csharp
using System.Text.Json;

using Social.Contracts;

namespace Social.Api.Tests;

public sealed class ContractsTests
{
	[Fact]
	public void Dtos_RoundTrip_InCamelCase()
	{
		var notification = new NotificationDto(
			Guid.CreateVersion7(), NotificationKinds.FriendshipEnded, Guid.CreateVersion7(), "Ada",
			new DateTimeOffset(2026, 10, 6, 12, 0, 0, TimeSpan.Zero), null);

		string json = JsonSerializer.Serialize(notification, ContractsJsonContext.Default.NotificationDto);
		NotificationDto? back = JsonSerializer.Deserialize(json, ContractsJsonContext.Default.NotificationDto);

		Assert.Contains("\"otherUserName\":\"Ada\"", json, StringComparison.Ordinal);
		Assert.Equal(notification, back);
	}

	[Fact]
	public void RegisterBody_CarriesTheBirthDateAsADate()
	{
		string json = JsonSerializer.Serialize(
			new RegisterAccountBody("Ada", "ada@x.com", new DateOnly(1990, 1, 2), "secret-pw"),
			ContractsJsonContext.Default.RegisterAccountBody);

		Assert.Contains("\"birthDate\":\"1990-01-02\"", json, StringComparison.Ordinal);
	}
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `bash Samples/build/test.sh "FullyQualifiedName~ContractsTests"`
Expected: build errors `CS0246: The type or namespace name 'NotificationDto' could not be found`.

- [ ] **Step 3: Write the contracts**

`Samples/Social.Contracts/Accounts.cs`:

```csharp
namespace Social.Contracts;

/// <summary>The body of <c>POST /accounts</c>.</summary>
public sealed record RegisterAccountBody(string Name, string Email, DateOnly BirthDate, string Password);

/// <summary>An account as its owner sees it.</summary>
public sealed record AccountDto(Guid Id, string Name, string Email, DateOnly BirthDate);

/// <summary>The body of <c>POST /auth/token</c>.</summary>
public sealed record TokenBody(string Email, string Password);

/// <summary>An access token and when it expires.</summary>
public sealed record TokenDto(string AccessToken, DateTimeOffset ExpiresAt);
```

`Samples/Social.Contracts/Social.cs`:

```csharp
namespace Social.Contracts;

/// <summary>A user as other users see it.</summary>
public sealed record UserDto(Guid Id, string Name);

/// <summary>A friend and since when.</summary>
public sealed record FriendDto(Guid Id, string Name, DateTimeOffset Since);

/// <summary>A pending friend request, sent or received.</summary>
public sealed record FriendRequestDto(Guid UserId, string Name, string Direction, DateTimeOffset RequestedOn);

/// <summary>The directions of a friend request.</summary>
public static class FriendRequestDirections
{
	public const string Incoming = "incoming";
	public const string Outgoing = "outgoing";
}

/// <summary>A notification of something another user did.</summary>
public sealed record NotificationDto(
	Guid Id, string Kind, Guid OtherUserId, string OtherUserName, DateTimeOffset OccurredOn, DateTimeOffset? ReadOn);
```

`Samples/Social.Contracts/NotificationKinds.cs`:

```csharp
namespace Social.Contracts;

/// <summary>The kinds of <see cref="NotificationDto"/>.</summary>
public static class NotificationKinds
{
	public const string FriendRequestReceived = "friend-request-received";
	public const string FriendRequestAccepted = "friend-request-accepted";
	public const string FriendshipEnded = "friendship-ended";
	public const string FriendAccountDeleted = "friend-account-deleted";
}
```

`Samples/Social.Contracts/ContractsJsonContext.cs`:

```csharp
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Social.Contracts;

/// <summary>JSON metadata of the contracts, shared by the API and the load client.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(RegisterAccountBody))]
[JsonSerializable(typeof(AccountDto))]
[JsonSerializable(typeof(TokenBody))]
[JsonSerializable(typeof(TokenDto))]
[JsonSerializable(typeof(UserDto))]
[JsonSerializable(typeof(FriendDto))]
[JsonSerializable(typeof(FriendRequestDto))]
[JsonSerializable(typeof(NotificationDto))]
public sealed partial class ContractsJsonContext : JsonSerializerContext;
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `bash Samples/build/test.sh "FullyQualifiedName~ContractsTests"`
Expected: `Passed! - Failed: 0, Passed: 2`

- [ ] **Step 5: Commit**

```bash
git add Samples/Social.Contracts Samples/Social.Api.Tests/ContractsTests.cs
git commit -m "Samples: contracts shared by the API and the load client, with their JSON metadata

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 3: Domain — pair ids, account and friendship aggregates

**Files:**
- Create: `Samples/Social.Api/Domain/PairId.cs`, `AccountEvents.cs`, `UserAccount.cs`, `FriendshipEvents.cs`, `FriendshipStates.cs`, `FriendshipError.cs`, `Friendship.cs`
- Test: `Samples/Social.Api.Tests/Domain/PairIdTests.cs`, `Samples/Social.Api.Tests/Domain/FriendshipTests.cs`, `Samples/Social.Api.Tests/Domain/UserAccountTests.cs`

**Interfaces:**
- Consumes: `System.Events.Domain.Aggregate`, `AggregateStateContext<TState>`, `IAggregateFactory<T>`, `CreateArgs`, `System.Events.DomainEvents.DomainEvent`, `System.States.State<TContext>`, `IOriginator`, `IMemento`, `System.CacheTypeAttribute`, `System.Events.EventNameAttribute`.
- Produces (namespace `Social.Api.Domain`):
  - `static class PairId { (Guid Low, Guid High) Order(Guid a, Guid b); Guid For(Guid a, Guid b); }`
  - events `AccountRegistered { required string Name; required string Email; required DateOnly BirthDate; required string PasswordHash; }`, `AccountDeleted`
  - `sealed class UserAccount : Aggregate, IAggregateFactory<UserAccount> { static UserAccount Register(Guid id, string name, string email, DateOnly birthDate, string passwordHash); bool Delete(); string Name; string Email; DateOnly BirthDate; string PasswordHash; bool IsDeleted; }`
  - `abstract record FriendshipEvent : DomainEvent { required Guid UserLow; required Guid UserHigh; }` and `FriendRequested { From, To }`, `FriendRequestAccepted { By }`, `FriendRequestDeclined { By }`, `FriendRequestCancelled { By }`, `FriendshipEnded { By }`, `UserBlocked { Blocker, Blocked, EndedFriendship, CancelledRequest }`, `UserUnblocked { Blocker, Blocked }`, `PairDissolved { DeletedUser, WereFriends }`
  - `enum FriendshipError { None, Self, AlreadyRequested, ReversePending, AlreadyFriends, YouBlocked, BlockedByOther, NoPendingRequest, NotRecipient, NotSender, NotFriends, AlreadyBlocked, NotBlocked }`
  - `enum FriendshipStatus { None, Requested, Friends }`
  - `sealed class Friendship : AggregateStateContext<FriendshipState>, IAggregateFactory<Friendship>, IOriginator` with `FriendshipStatus Status`, `Guid? RequestedBy`, `bool IsBlocking(Guid blocker, Guid blocked)`, `bool Involves(Guid user)`, and rule methods `FriendshipError Request(Guid from, Guid to)`, `Accept(Guid by)`, `Decline(Guid by)`, `Cancel(Guid by)`, `End(Guid by)`, `Block(Guid blocker, Guid blocked)`, `Unblock(Guid blocker, Guid blocked)`, `bool Dissolve(Guid deletedUser)`
  - `sealed record FriendshipMemento(Guid UserLow, Guid UserHigh, FriendshipStatus Status, Guid? RequestedBy, Guid[] BlockedBy) : IMemento` with `[CacheType("Social.FriendshipMemento")]`

- [ ] **Step 1: Write the failing domain tests**

`Samples/Social.Api.Tests/Domain/PairIdTests.cs`:

```csharp
using Social.Api.Domain;

namespace Social.Api.Tests.Domain;

public sealed class PairIdTests
{
	[Fact]
	public void SamePair_EitherOrder_SameId()
	{
		Guid a = Guid.CreateVersion7(), b = Guid.CreateVersion7();

		Assert.Equal(PairId.For(a, b), PairId.For(b, a));
		Assert.NotEqual(Guid.Empty, PairId.For(a, b));
	}

	[Fact]
	public void DifferentPairs_DifferentIds() =>
		Assert.NotEqual(
			PairId.For(Guid.CreateVersion7(), Guid.CreateVersion7()),
			PairId.For(Guid.CreateVersion7(), Guid.CreateVersion7()));

	[Fact]
	public void Id_IsAVersion5Uuid() =>
		Assert.Equal(5, PairId.For(Guid.CreateVersion7(), Guid.CreateVersion7()).Version);
}
```

`Samples/Social.Api.Tests/Domain/FriendshipTests.cs`:

```csharp
using System.Events.DomainEvents;

using Social.Api.Domain;

namespace Social.Api.Tests.Domain;

public sealed class FriendshipTests
{
	private readonly Guid _a = Guid.CreateVersion7();
	private readonly Guid _b = Guid.CreateVersion7();

	private Friendship Requested()
	{
		var friendship = Friendship.Create(System.Events.Domain.CreateArgs.Empty);
		Assert.Equal(FriendshipError.None, friendship.Request(_a, _b));
		return friendship;
	}

	private Friendship Friends()
	{
		Friendship friendship = Requested();
		Assert.Equal(FriendshipError.None, friendship.Accept(_b));
		return friendship;
	}

	[Fact]
	public void Request_StartsThePairStream_Pending()
	{
		Friendship friendship = Requested();

		Assert.Equal(PairId.For(_a, _b), friendship.StreamId);
		Assert.Equal(FriendshipStatus.Requested, friendship.Status);
		Assert.Equal(_a, friendship.RequestedBy);
		Assert.IsType<FriendRequested>(Assert.Single(friendship.GetUncommittedEvents()));
	}

	[Fact]
	public void Request_Yourself_IsRefused() =>
		Assert.Equal(FriendshipError.Self, Friendship.Create(System.Events.Domain.CreateArgs.Empty).Request(_a, _a));

	[Fact]
	public void Request_Twice_IsAlreadyRequested() =>
		Assert.Equal(FriendshipError.AlreadyRequested, Requested().Request(_a, _b));

	[Fact]
	public void Request_WhileTheReverseIsPending_IsRefused() =>
		Assert.Equal(FriendshipError.ReversePending, Requested().Request(_b, _a));

	[Fact]
	public void Accept_ByTheRecipient_MakesFriends()
	{
		Friendship friendship = Friends();

		Assert.Equal(FriendshipStatus.Friends, friendship.Status);
		Assert.Null(friendship.RequestedBy);
	}

	[Fact]
	public void Accept_ByTheSender_IsRefused() =>
		Assert.Equal(FriendshipError.NotRecipient, Requested().Accept(_a));

	[Fact]
	public void Accept_WithoutRequest_IsRefused() =>
		Assert.Equal(FriendshipError.NoPendingRequest, Friendship.Create(System.Events.Domain.CreateArgs.Empty).Accept(_b));

	[Fact]
	public void Decline_ByTheRecipient_ClearsTheRequest()
	{
		Friendship friendship = Requested();

		Assert.Equal(FriendshipError.None, friendship.Decline(_b));
		Assert.Equal(FriendshipStatus.None, friendship.Status);
	}

	[Fact]
	public void Cancel_OnlyByTheSender()
	{
		Friendship friendship = Requested();

		Assert.Equal(FriendshipError.NotSender, friendship.Cancel(_b));
		Assert.Equal(FriendshipError.None, friendship.Cancel(_a));
		Assert.Equal(FriendshipStatus.None, friendship.Status);
	}

	[Fact]
	public void Request_BetweenFriends_IsAlreadyFriends() =>
		Assert.Equal(FriendshipError.AlreadyFriends, Friends().Request(_b, _a));

	[Fact]
	public void End_EitherParty_EndsTheFriendship()
	{
		Friendship friendship = Friends();

		Assert.Equal(FriendshipError.None, friendship.End(_b));
		Assert.Equal(FriendshipStatus.None, friendship.Status);
		Assert.Equal(FriendshipError.NotFriends, friendship.End(_a));
	}

	[Fact]
	public void Block_EndsTheFriendship_AndSaysSo()
	{
		Friendship friendship = Friends();

		Assert.Equal(FriendshipError.None, friendship.Block(_a, _b));

		UserBlocked blocked = Assert.IsType<UserBlocked>(friendship.GetUncommittedEvents().Last());
		Assert.True(blocked.EndedFriendship);
		Assert.Equal(FriendshipStatus.None, friendship.Status);
		Assert.True(friendship.IsBlocking(_a, _b));
		Assert.False(friendship.IsBlocking(_b, _a));
	}

	[Fact]
	public void Blocked_CannotRequest_BlockerMustUnblock()
	{
		var friendship = Friendship.Create(System.Events.Domain.CreateArgs.Empty);
		Assert.Equal(FriendshipError.None, friendship.Block(_a, _b));

		Assert.Equal(FriendshipError.BlockedByOther, friendship.Request(_b, _a));
		Assert.Equal(FriendshipError.YouBlocked, friendship.Request(_a, _b));
		Assert.Equal(FriendshipError.AlreadyBlocked, friendship.Block(_a, _b));
		Assert.Equal(FriendshipError.None, friendship.Unblock(_a, _b));
		Assert.Equal(FriendshipError.NotBlocked, friendship.Unblock(_a, _b));
		Assert.Equal(FriendshipError.None, friendship.Request(_a, _b));
	}

	[Fact]
	public void Block_Yourself_IsRefused() =>
		Assert.Equal(FriendshipError.Self, Friendship.Create(System.Events.Domain.CreateArgs.Empty).Block(_a, _a));

	[Fact]
	public void Dissolve_ClearsEverything_AndRemembersFriends()
	{
		Friendship friendship = Friends();
		Assert.Equal(FriendshipError.None, friendship.Block(_b, _a));
		Assert.Equal(FriendshipError.None, friendship.Unblock(_b, _a));
		Assert.Equal(FriendshipError.None, friendship.Request(_a, _b));
		Assert.Equal(FriendshipError.None, friendship.Accept(_b));

		Assert.True(friendship.Dissolve(_a));

		PairDissolved dissolved = Assert.IsType<PairDissolved>(friendship.GetUncommittedEvents().Last());
		Assert.True(dissolved.WereFriends);
		Assert.Equal(FriendshipStatus.None, friendship.Status);
		Assert.False(friendship.Dissolve(_a));
	}

	[Fact]
	public void Replay_RebuildsStateAndBlocks()
	{
		Friendship original = Friends();
		Assert.Equal(FriendshipError.None, original.Block(_b, _a));
		IDomainEvent[] history = [.. original.GetUncommittedEvents()];

		var replayed = Friendship.Create(System.Events.Domain.CreateArgs.Empty);
		replayed.LoadFromHistory(history);

		Assert.Equal(FriendshipStatus.None, replayed.Status);
		Assert.True(replayed.IsBlocking(_b, _a));
	}

	[Fact]
	public void Memento_RestoresStateAndBlocks()
	{
		Friendship original = Requested();
		Assert.Equal(FriendshipError.None, original.Block(_b, _a));
		Assert.Equal(FriendshipError.None, original.Unblock(_b, _a));
		Assert.Equal(FriendshipError.None, original.Request(_a, _b));

		var restored = Friendship.Create(System.Events.Domain.CreateArgs.Empty);
		restored.Restore(original.Save());

		Assert.Equal(FriendshipStatus.Requested, restored.Status);
		Assert.Equal(_a, restored.RequestedBy);
		Assert.True(restored.Involves(_b));
	}
}
```

`Samples/Social.Api.Tests/Domain/UserAccountTests.cs`:

```csharp
using Social.Api.Domain;

namespace Social.Api.Tests.Domain;

public sealed class UserAccountTests
{
	[Fact]
	public void Register_ThenDelete_Once()
	{
		Guid id = Guid.CreateVersion7();
		UserAccount account = UserAccount.Register(id, "Ada", "ada@x.com", new DateOnly(1990, 1, 1), "hash");

		Assert.Equal(id, account.StreamId);
		Assert.Equal("ada@x.com", account.Email);
		Assert.True(account.Delete());
		Assert.True(account.IsDeleted);
		Assert.False(account.Delete());
		Assert.Equal(2, account.GetUncommittedEvents().Count);
	}
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `bash Samples/build/test.sh "FullyQualifiedName~Social.Api.Tests.Domain"`
Expected: build errors `CS0246: The type or namespace name 'Friendship' could not be found`.

- [ ] **Step 3: Write the domain**

`Samples/Social.Api/Domain/PairId.cs`:

```csharp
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
```

`Samples/Social.Api/Domain/AccountEvents.cs`:

```csharp
using System.Events;
using System.Events.DomainEvents;

namespace Social.Api.Domain;

[EventName("Social.AccountRegistered.v1")]
public sealed record AccountRegistered : DomainEvent
{
	public required string Name { get; init; }
	public required string Email { get; init; }
	public required DateOnly BirthDate { get; init; }
	public required string PasswordHash { get; init; }
}

[EventName("Social.AccountDeleted.v1")]
public sealed record AccountDeleted : DomainEvent;
```

`Samples/Social.Api/Domain/UserAccount.cs`:

```csharp
using System.Events.Domain;

namespace Social.Api.Domain;

/// <summary>A user account, one stream per account.</summary>
public sealed class UserAccount : Aggregate, IAggregateFactory<UserAccount>
{
	public UserAccount()
	{
		On<AccountRegistered>(@event =>
		{
			Name = @event.Name;
			Email = @event.Email;
			BirthDate = @event.BirthDate;
			PasswordHash = @event.PasswordHash;
		});
		On<AccountDeleted>(_ => IsDeleted = true);
	}

	public string Name { get; private set; } = string.Empty;
	public string Email { get; private set; } = string.Empty;
	public DateOnly BirthDate { get; private set; }
	public string PasswordHash { get; private set; } = string.Empty;
	public bool IsDeleted { get; private set; }

	public static UserAccount Create(CreateArgs args) => new();

	public static UserAccount Register(Guid id, string name, string email, DateOnly birthDate, string passwordHash)
	{
		var account = new UserAccount();
		account.AppendEvent(new AccountRegistered
		{
			StreamId = id,
			Name = name,
			Email = email,
			BirthDate = birthDate,
			PasswordHash = passwordHash,
		});
		return account;
	}

	/// <summary>Deletes the account; <see langword="false"/> when it already is.</summary>
	public bool Delete()
	{
		if (IsDeleted)
		{
			return false;
		}

		AppendEvent(new AccountDeleted { StreamId = StreamId });
		return true;
	}
}
```

`Samples/Social.Api/Domain/FriendshipEvents.cs`:

```csharp
using System.Events;
using System.Events.DomainEvents;

namespace Social.Api.Domain;

/// <summary>An event of the stream of a pair of users.</summary>
public abstract record FriendshipEvent : DomainEvent
{
	public required Guid UserLow { get; init; }
	public required Guid UserHigh { get; init; }
}

[EventName("Social.FriendRequested.v1")]
public sealed record FriendRequested : FriendshipEvent
{
	public required Guid From { get; init; }
	public required Guid To { get; init; }
}

[EventName("Social.FriendRequestAccepted.v1")]
public sealed record FriendRequestAccepted : FriendshipEvent
{
	public required Guid By { get; init; }
}

[EventName("Social.FriendRequestDeclined.v1")]
public sealed record FriendRequestDeclined : FriendshipEvent
{
	public required Guid By { get; init; }
}

[EventName("Social.FriendRequestCancelled.v1")]
public sealed record FriendRequestCancelled : FriendshipEvent
{
	public required Guid By { get; init; }
}

[EventName("Social.FriendshipEnded.v1")]
public sealed record FriendshipEnded : FriendshipEvent
{
	public required Guid By { get; init; }
}

[EventName("Social.UserBlocked.v1")]
public sealed record UserBlocked : FriendshipEvent
{
	public required Guid Blocker { get; init; }
	public required Guid Blocked { get; init; }
	public bool EndedFriendship { get; init; }
	public bool CancelledRequest { get; init; }
}

[EventName("Social.UserUnblocked.v1")]
public sealed record UserUnblocked : FriendshipEvent
{
	public required Guid Blocker { get; init; }
	public required Guid Blocked { get; init; }
}

[EventName("Social.PairDissolved.v1")]
public sealed record PairDissolved : FriendshipEvent
{
	public required Guid DeletedUser { get; init; }
	public bool WereFriends { get; init; }
}
```

`Samples/Social.Api/Domain/FriendshipError.cs`:

```csharp
namespace Social.Api.Domain;

/// <summary>The outcome of a friendship rule.</summary>
public enum FriendshipError
{
	None,
	Self,
	AlreadyRequested,
	ReversePending,
	AlreadyFriends,
	YouBlocked,
	BlockedByOther,
	NoPendingRequest,
	NotRecipient,
	NotSender,
	NotFriends,
	AlreadyBlocked,
	NotBlocked,
}

/// <summary>The state of a pair, apart from its blocks.</summary>
public enum FriendshipStatus
{
	None,
	Requested,
	Friends,
}
```

`Samples/Social.Api/Domain/FriendshipStates.cs`:

```csharp
using System.States;

namespace Social.Api.Domain;

/// <summary>A state of <see cref="Friendship"/>.</summary>
public abstract class FriendshipState : State<Friendship>
{
	public abstract FriendshipStatus Status { get; }
}

public sealed class NoneState : FriendshipState
{
	public override FriendshipStatus Status => FriendshipStatus.None;
}

public sealed class RequestedState : FriendshipState
{
	public override FriendshipStatus Status => FriendshipStatus.Requested;
}

public sealed class FriendsState : FriendshipState
{
	public override FriendshipStatus Status => FriendshipStatus.Friends;
}
```

`Samples/Social.Api/Domain/Friendship.cs`:

```csharp
using System.Events.Domain;
using System.States;

namespace Social.Api.Domain;

/// <summary>The relationship of a pair of users, one stream per pair: a pending request, a friendship, and the blocks
/// each user set on the other. The state follows the events, so a replay rebuilds it.</summary>
public sealed class Friendship : AggregateStateContext<FriendshipState>, IAggregateFactory<Friendship>, IOriginator
{
	private readonly HashSet<Guid> _blockers = [];

	public Friendship() : base(new NoneState())
	{
		On<FriendRequested>(@event =>
		{
			Pair(@event);
			RequestedBy = @event.From;
			TransitionToState(new RequestedState());
		});
		On<FriendRequestAccepted>(@event => ToNone(@event, new FriendsState()));
		On<FriendRequestDeclined>(@event => ToNone(@event, new NoneState()));
		On<FriendRequestCancelled>(@event => ToNone(@event, new NoneState()));
		On<FriendshipEnded>(@event => ToNone(@event, new NoneState()));
		On<UserBlocked>(@event =>
		{
			Pair(@event);
			_ = _blockers.Add(@event.Blocker);
			RequestedBy = null;
			TransitionToState(new NoneState());
		});
		On<UserUnblocked>(@event =>
		{
			Pair(@event);
			_ = _blockers.Remove(@event.Blocker);
		});
		On<PairDissolved>(@event =>
		{
			Pair(@event);
			_blockers.Clear();
			RequestedBy = null;
			TransitionToState(new NoneState());
		});
	}

	public Guid UserLow { get; private set; }
	public Guid UserHigh { get; private set; }
	public Guid? RequestedBy { get; private set; }
	public FriendshipStatus Status => CurrentState.Status;

	public static Friendship Create(CreateArgs args) => new();

	public bool Involves(Guid user) => user == UserLow || user == UserHigh;

	public bool IsBlocking(Guid blocker, Guid blocked) =>
		blocker != blocked && _blockers.Contains(blocker) && Involves(blocked);

	public FriendshipError Request(Guid from, Guid to)
	{
		if (from == to)
		{
			return FriendshipError.Self;
		}

		Assign(from, to);
		if (_blockers.Contains(to))
		{
			return FriendshipError.BlockedByOther;
		}

		if (_blockers.Contains(from))
		{
			return FriendshipError.YouBlocked;
		}

		switch (Status)
		{
			case FriendshipStatus.Friends:
				return FriendshipError.AlreadyFriends;
			case FriendshipStatus.Requested:
				return RequestedBy == from ? FriendshipError.AlreadyRequested : FriendshipError.ReversePending;
			default:
				AppendEvent(new FriendRequested { StreamId = Id(), UserLow = UserLow, UserHigh = UserHigh, From = from, To = to });
				return FriendshipError.None;
		}
	}

	public FriendshipError Accept(Guid by) => Respond(by, recipient: true, static (pair, by) =>
		new FriendRequestAccepted { StreamId = pair.Id(), UserLow = pair.UserLow, UserHigh = pair.UserHigh, By = by });

	public FriendshipError Decline(Guid by) => Respond(by, recipient: true, static (pair, by) =>
		new FriendRequestDeclined { StreamId = pair.Id(), UserLow = pair.UserLow, UserHigh = pair.UserHigh, By = by });

	public FriendshipError Cancel(Guid by) => Respond(by, recipient: false, static (pair, by) =>
		new FriendRequestCancelled { StreamId = pair.Id(), UserLow = pair.UserLow, UserHigh = pair.UserHigh, By = by });

	public FriendshipError End(Guid by)
	{
		if (Status != FriendshipStatus.Friends)
		{
			return FriendshipError.NotFriends;
		}

		AppendEvent(new FriendshipEnded { StreamId = Id(), UserLow = UserLow, UserHigh = UserHigh, By = by });
		return FriendshipError.None;
	}

	public FriendshipError Block(Guid blocker, Guid blocked)
	{
		if (blocker == blocked)
		{
			return FriendshipError.Self;
		}

		Assign(blocker, blocked);
		if (_blockers.Contains(blocker))
		{
			return FriendshipError.AlreadyBlocked;
		}

		AppendEvent(new UserBlocked
		{
			StreamId = Id(),
			UserLow = UserLow,
			UserHigh = UserHigh,
			Blocker = blocker,
			Blocked = blocked,
			EndedFriendship = Status == FriendshipStatus.Friends,
			CancelledRequest = Status == FriendshipStatus.Requested,
		});
		return FriendshipError.None;
	}

	public FriendshipError Unblock(Guid blocker, Guid blocked)
	{
		if (blocker == blocked)
		{
			return FriendshipError.Self;
		}

		if (!_blockers.Contains(blocker))
		{
			return FriendshipError.NotBlocked;
		}

		AppendEvent(new UserUnblocked { StreamId = Id(), UserLow = UserLow, UserHigh = UserHigh, Blocker = blocker, Blocked = blocked });
		return FriendshipError.None;
	}

	/// <summary>Ends whatever the pair holds because <paramref name="deletedUser"/> deleted the account;
	/// <see langword="false"/> when there is nothing to end.</summary>
	public bool Dissolve(Guid deletedUser)
	{
		if (Status == FriendshipStatus.None && _blockers.Count == 0)
		{
			return false;
		}

		AppendEvent(new PairDissolved
		{
			StreamId = Id(),
			UserLow = UserLow,
			UserHigh = UserHigh,
			DeletedUser = deletedUser,
			WereFriends = Status == FriendshipStatus.Friends,
		});
		return true;
	}

	public IMemento Save() =>
		new FriendshipMemento(UserLow, UserHigh, Status, RequestedBy, [.. _blockers]);

	public void Restore(IMemento memento)
	{
		var state = (FriendshipMemento)memento;
		(UserLow, UserHigh, RequestedBy) = (state.UserLow, state.UserHigh, state.RequestedBy);
		_blockers.Clear();
		_blockers.UnionWith(state.BlockedBy);
		TransitionToState(state.Status switch
		{
			FriendshipStatus.Requested => new RequestedState(),
			FriendshipStatus.Friends => new FriendsState(),
			_ => new NoneState(),
		});
	}

	private Guid Id() => IsEmpty ? PairId.For(UserLow, UserHigh) : StreamId;

	private void Assign(Guid a, Guid b)
	{
		if (UserLow == Guid.Empty)
		{
			(UserLow, UserHigh) = PairId.Order(a, b);
		}
	}

	private void Pair(FriendshipEvent @event) => (UserLow, UserHigh) = (@event.UserLow, @event.UserHigh);

	private void ToNone(FriendshipEvent @event, FriendshipState next)
	{
		Pair(@event);
		RequestedBy = null;
		TransitionToState(next);
	}

	private FriendshipError Respond(Guid by, bool recipient, Func<Friendship, Guid, FriendshipEvent> create)
	{
		if (Status != FriendshipStatus.Requested)
		{
			return FriendshipError.NoPendingRequest;
		}

		bool isSender = RequestedBy == by;
		if (recipient == isSender)
		{
			return recipient ? FriendshipError.NotRecipient : FriendshipError.NotSender;
		}

		AppendEvent(create(this, by));
		return FriendshipError.None;
	}
}

/// <summary>A snapshot of <see cref="Friendship"/>.</summary>
[System.CacheType("Social.FriendshipMemento")]
public sealed record FriendshipMemento(Guid UserLow, Guid UserHigh, FriendshipStatus Status, Guid? RequestedBy, Guid[] BlockedBy)
	: IMemento;
```

- [ ] **Step 4: Run the domain tests**

Run: `bash Samples/build/test.sh "FullyQualifiedName~Social.Api.Tests.Domain"`
Expected: `Passed! - Failed: 0, Passed: 22`. If `Memento_RestoresStateAndBlocks` fails on the transition, read `Samples/docs/api-events.md` §2 (state machine) and make `Restore` reach the state the same way the `On` handlers do.

- [ ] **Step 5: Commit**

```bash
git add Samples/Social.Api/Domain Samples/Social.Api.Tests/Domain
git commit -m "Samples: the account and friendship aggregates, the pair stream id and the friendship rules

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 4: Persistence and the API bootstrap

**Files:**
- Create: `Samples/Social.Api/Persistence/Rows.cs`, `Samples/Social.Api/Persistence/Schema.cs`, `Samples/Social.Api/SocialJsonContext.cs`, `Samples/Social.Api/Security/SecurityOptions.cs`, `Samples/Social.Api/Security/DeletedAccounts.cs`, `Samples/Social.Api/Features/DatabaseHealthCheck.cs`, `Samples/Social.Api/appsettings.json`
- Modify: `Samples/Social.Api/Program.cs` (full bootstrap)
- Test: `Samples/Social.Api.Tests/ApiFixture.cs`, `Samples/Social.Api.Tests/BootstrapTests.cs`

**Interfaces:**
- Consumes: Task 3 domain types; `Samples/docs/api-events.md` §5 (registration), `api-data.md` §1 (AddXData), `api-web.md` §1 (bootstrap).
- Produces:
  - rows (namespace `Social.Api.Persistence`, `[DataRecord]`, schema `Social`): `UserRow { Guid Id; string Name; string Email; DateOnly BirthDate; string PasswordHash; DateTimeOffset RegisteredOn }`, `FriendshipRow { Guid UserLow; Guid UserHigh; string Status; Guid? RequestedBy; DateTimeOffset UpdatedOn }`, `BlockRow { Guid BlockerId; Guid BlockedId }`, `NotificationRow { Guid Id; Guid UserId; string Kind; Guid OtherUserId; string OtherUserName; DateTimeOffset OccurredOn; DateTimeOffset? ReadOn }`
  - `FriendshipRowStatus.Requested = "requested"`, `.Friends = "friends"`
  - `static class Schema { Task EnsureAsync(NpgsqlDataSource dataSource, CancellationToken ct); }`
  - `sealed class SecurityOptions { int PasswordIterations; string JwtKey; string JwtIssuer; TimeSpan TokenLifetime }` bound from section `Security`
  - `sealed class DeletedAccounts { void Add(Guid id); bool Contains(Guid id); }`
  - `partial class SocialJsonContext : JsonSerializerContext` (HTTP and event metadata)
  - test fixture `ApiFixture` (collection `"api"`) with `HttpClient CreateClient()` and `string ConnectionString`

- [ ] **Step 1: Write the fixture and the failing bootstrap tests**

`Samples/Social.Api.Tests/ApiFixture.cs`:

```csharp
using Microsoft.AspNetCore.Mvc.Testing;

using Testcontainers.PostgreSql;

namespace Social.Api.Tests;

[CollectionDefinition("api")]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>;

/// <summary>The API on a PostgreSQL container, shared by the API tests (each test uses its own users).</summary>
public sealed class ApiFixture : IAsyncLifetime
{
	private readonly PostgreSqlContainer _database = new PostgreSqlBuilder("postgres:17-alpine").Build();
	private WebApplicationFactory<Program>? _factory;

	public string ConnectionString => _database.GetConnectionString();

	public HttpClient CreateClient() => _factory!.CreateClient();

	public async Task InitializeAsync()
	{
		await _database.StartAsync();
		Environment.SetEnvironmentVariable("ConnectionStrings__Social", ConnectionString);
		Environment.SetEnvironmentVariable("Security__JwtKey", "tests-only-signing-key-of-at-least-32-bytes");
		Environment.SetEnvironmentVariable("Security__PasswordIterations", "1000");
		Environment.SetEnvironmentVariable("Scheduler__SchedulerFrequency", "1000");
		_factory = new WebApplicationFactory<Program>();
		_ = _factory.Server;
	}

	public async Task DisposeAsync()
	{
		if (_factory is not null)
		{
			await _factory.DisposeAsync();
		}

		await _database.DisposeAsync();
	}
}
```

`Samples/Social.Api.Tests/BootstrapTests.cs`:

```csharp
using System.Net;

using Npgsql;

namespace Social.Api.Tests;

[Collection("api")]
public sealed class BootstrapTests(ApiFixture api)
{
	[Fact]
	public async Task Health_IsHealthy()
	{
		using HttpClient client = api.CreateClient();

		using HttpResponseMessage response = await client.GetAsync(new Uri("/health", UriKind.Relative));

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
	}

	[Theory]
	[InlineData("Social", "Users")]
	[InlineData("Social", "Friendships")]
	[InlineData("Social", "Blocks")]
	[InlineData("Social", "Notifications")]
	[InlineData("Event", "EventDomain")]
	[InlineData("Event", "EventOutbox")]
	public async Task Schema_IsCreatedAtStartup(string schema, string table)
	{
		await using NpgsqlDataSource dataSource = NpgsqlDataSource.Create(api.ConnectionString);
		await using NpgsqlCommand command = dataSource.CreateCommand(
			"SELECT count(*) FROM information_schema.tables WHERE table_schema = $1 AND table_name = $2");
		command.Parameters.AddWithValue(schema);
		command.Parameters.AddWithValue(table);

		Assert.Equal(1L, (long)(await command.ExecuteScalarAsync())!);
	}
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `bash Samples/build/test.sh "FullyQualifiedName~BootstrapTests"`
Expected: `Health_IsHealthy` fails with `404 NotFound` (the placeholder host maps nothing) and the schema tests fail with `Assert.Equal() Failure: Expected: 1, Actual: 0`.

- [ ] **Step 3: Write the rows and the schema**

`Samples/Social.Api/Persistence/Rows.cs`:

```csharp
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data;

namespace Social.Api.Persistence;

[DataRecord]
[Table("Users", Schema = "Social")]
public sealed class UserRow
{
	[Key] public Guid Id { get; set; }
	public string Name { get; set; } = string.Empty;
	public string Email { get; set; } = string.Empty;
	public DateOnly BirthDate { get; set; }
	public string PasswordHash { get; set; } = string.Empty;
	public DateTimeOffset RegisteredOn { get; set; }
}

[DataRecord]
[Table("Friendships", Schema = "Social")]
public sealed class FriendshipRow
{
	[Key] public Guid UserLow { get; set; }
	[Key] public Guid UserHigh { get; set; }
	public string Status { get; set; } = FriendshipRowStatus.Requested;
	public Guid? RequestedBy { get; set; }
	public DateTimeOffset UpdatedOn { get; set; }
}

public static class FriendshipRowStatus
{
	public const string Requested = "requested";
	public const string Friends = "friends";
}

[DataRecord]
[Table("Blocks", Schema = "Social")]
public sealed class BlockRow
{
	[Key] public Guid BlockerId { get; set; }
	[Key] public Guid BlockedId { get; set; }
}

[DataRecord]
[Table("Notifications", Schema = "Social")]
public sealed class NotificationRow
{
	[Key] public Guid Id { get; set; }
	public Guid UserId { get; set; }
	public string Kind { get; set; } = string.Empty;
	public Guid OtherUserId { get; set; }
	public string OtherUserName { get; set; } = string.Empty;
	public DateTimeOffset OccurredOn { get; set; }
	public DateTimeOffset? ReadOn { get; set; }
}
```

`Samples/Social.Api/Persistence/Schema.cs`:

```csharp
using System.Events.Data.Scripts;

using Npgsql;

namespace Social.Api.Persistence;

/// <summary>Creates the event tables and the read tables at startup (idempotent).</summary>
internal static class Schema
{
	private const string ReadTables = """
		CREATE SCHEMA IF NOT EXISTS "Social";
		CREATE TABLE IF NOT EXISTS "Social"."Users" (
			"Id" uuid PRIMARY KEY, "Name" text NOT NULL, "Email" text NOT NULL, "BirthDate" date NOT NULL,
			"PasswordHash" text NOT NULL, "RegisteredOn" timestamptz NOT NULL);
		CREATE UNIQUE INDEX IF NOT EXISTS "UX_Users_Email" ON "Social"."Users" ("Email");
		CREATE TABLE IF NOT EXISTS "Social"."Friendships" (
			"UserLow" uuid NOT NULL, "UserHigh" uuid NOT NULL, "Status" text NOT NULL, "RequestedBy" uuid NULL,
			"UpdatedOn" timestamptz NOT NULL, PRIMARY KEY ("UserLow", "UserHigh"));
		CREATE INDEX IF NOT EXISTS "IX_Friendships_UserHigh" ON "Social"."Friendships" ("UserHigh");
		CREATE TABLE IF NOT EXISTS "Social"."Blocks" (
			"BlockerId" uuid NOT NULL, "BlockedId" uuid NOT NULL, PRIMARY KEY ("BlockerId", "BlockedId"));
		CREATE INDEX IF NOT EXISTS "IX_Blocks_BlockedId" ON "Social"."Blocks" ("BlockedId");
		CREATE TABLE IF NOT EXISTS "Social"."Notifications" (
			"Id" uuid PRIMARY KEY, "UserId" uuid NOT NULL, "Kind" text NOT NULL, "OtherUserId" uuid NOT NULL,
			"OtherUserName" text NOT NULL, "OccurredOn" timestamptz NOT NULL, "ReadOn" timestamptz NULL);
		CREATE INDEX IF NOT EXISTS "IX_Notifications_UserId_Id" ON "Social"."Notifications" ("UserId", "Id");
		""";

	public static async Task EnsureAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
	{
		await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
		await using NpgsqlCommand command = connection.CreateCommand();
		command.CommandText = EventTableScriptProviders.PostgreSql.GetCreateAllTablesScript() + ReadTables;
		_ = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
	}
}
```

- [ ] **Step 4: Write the options, the deleted-account set, the health check and the JSON context**

`Samples/Social.Api/Security/SecurityOptions.cs`:

```csharp
using System.ComponentModel.DataAnnotations;

namespace Social.Api.Security;

/// <summary>Section <c>Security</c>.</summary>
public sealed class SecurityOptions
{
	[Range(1, 10_000_000)]
	public int PasswordIterations { get; set; } = System.TextCryptography.DefaultPasswordIterations;

	[Required, MinLength(32)]
	public string JwtKey { get; set; } = string.Empty;

	public string JwtIssuer { get; set; } = "social";

	public TimeSpan TokenLifetime { get; set; } = TimeSpan.FromHours(1);
}
```

`Samples/Social.Api/Security/DeletedAccounts.cs`:

```csharp
using System.Collections.Concurrent;

namespace Social.Api.Security;

/// <summary>The accounts deleted since the API started: their tokens are refused. One API instance only.</summary>
public sealed class DeletedAccounts
{
	private readonly ConcurrentDictionary<Guid, byte> _ids = new();

	public void Add(Guid id) => _ids[id] = 0;

	public bool Contains(Guid id) => _ids.ContainsKey(id);
}
```

`Samples/Social.Api/Features/DatabaseHealthCheck.cs`:

```csharp
using Microsoft.Extensions.Diagnostics.HealthChecks;

using Npgsql;

namespace Social.Api.Features;

/// <summary>Healthy when the database answers.</summary>
internal sealed class DatabaseHealthCheck(NpgsqlDataSource dataSource) : IHealthCheck
{
	public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
	{
		try
		{
			await using NpgsqlCommand command = dataSource.CreateCommand("SELECT 1");
			_ = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
			return HealthCheckResult.Healthy();
		}
		catch (NpgsqlException exception)
		{
			return HealthCheckResult.Unhealthy("The database does not answer.", exception);
		}
	}
}
```

`Samples/Social.Api/SocialJsonContext.cs` (the request, result and paged entries grow with Tasks 5–8; each task adds its own):

```csharp
using System.Results;
using System.Text.Json;
using System.Text.Json.Serialization;

using Social.Api.Domain;

namespace Social.Api;

/// <summary>JSON metadata of the HTTP payloads, of every Result an endpoint declares, and of every stored event and
/// snapshot (the event store serializes by runtime type through the same context).</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Result))]
[JsonSerializable(typeof(AccountRegistered))]
[JsonSerializable(typeof(AccountDeleted))]
[JsonSerializable(typeof(FriendRequested))]
[JsonSerializable(typeof(FriendRequestAccepted))]
[JsonSerializable(typeof(FriendRequestDeclined))]
[JsonSerializable(typeof(FriendRequestCancelled))]
[JsonSerializable(typeof(FriendshipEnded))]
[JsonSerializable(typeof(UserBlocked))]
[JsonSerializable(typeof(UserUnblocked))]
[JsonSerializable(typeof(PairDissolved))]
[JsonSerializable(typeof(FriendshipMemento))]
internal sealed partial class SocialJsonContext : JsonSerializerContext;
```

`Samples/Social.Api/appsettings.json`:

```json
{
  "Logging": { "LogLevel": { "Default": "Warning", "Microsoft.Hosting.Lifetime": "Information" } },
  "Security": { "JwtIssuer": "social" },
  "Scheduler": { "SchedulerFrequency": 1000, "BatchSize": 500, "MaxConcurrentProcessors": 8 }
}
```

- [ ] **Step 5: Write the bootstrap**

`Samples/Social.Api/Program.cs`:

```csharp
using System.Data;
using System.Events.Domain;
using System.Events.Generated;
using System.Events.IntegrationEvents;
using System.Handlers;
using System.Handlers.Generated;
using System.Security.Claims;
using System.Text;

using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

using Npgsql;

using Social.Api;
using Social.Api.Domain;
using Social.Api.Features;
using Social.Api.Persistence;
using Social.Api.Security;

WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(args);

string connectionString = builder.Configuration.GetConnectionString("Social")
	?? throw new InvalidOperationException("ConnectionStrings:Social is required.");
NpgsqlDataSource dataSource = new NpgsqlSlimDataSourceBuilder(connectionString).Build();
builder.Services.AddSingleton(dataSource);

builder.Services.AddOptions<SecurityOptions>().Bind(builder.Configuration.GetSection("Security")).ValidateDataAnnotations().ValidateOnStart();
builder.Services.Configure<SchedulerOptions>(builder.Configuration.GetSection("Scheduler"));
builder.Services.Configure<SnapshotOptions>(options => options.SnapshotFrequency = 50);
builder.Services.Configure<EventContextOptions>(options => options.CorrelationIdHeaderName = "X-Correlation-Id");
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<DeletedAccounts>();

// HTTP JSON, and the IJsonSerializerContext the event store and the paged results serialize through.
builder.Services
	.AddXJsonSerializerOptions(options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, SocialJsonContext.Default))
	.AddXCacheTypesGenerated();

// Data: one connection per request, shared by the read tables and the event store.
builder.Services.AddXData(data => data
	.UseDataSource(dataSource, SqlDialect.PostgreSql)
	.AddRepository<UserRow>()
	.AddRepository<FriendshipRow>()
	.AddRepository<BlockRow>()
	.AddRepository<NotificationRow>());

// Events: aggregates, outbox, scheduler, inbox.
builder.Services
	.AddXEventContextAccessor()
	.AddXEventContextMiddleware()
	.AddXDomainEventEnricher()
	.AddXIntegrationEventEnricher()
	.AddXEventPublisher()
	.AddXSocialApiEventConsumers()
	.AddXEventConverterProvider()
	.AddXEventConverters()
	.AddXAllEventStores()
	.AddXPendingIntegrationEvents()
	.AddXAggregateStore<UserAccount>()
	.AddXAggregateStore<Friendship>()
	.AddXScheduler()
	.AddXHostedScheduler();

// Results, validation, mediator, routes.
builder.Services
	.AddXResultMiddleware()
	.AddXResultProblemDetails()
	.AddXResultEndpointValidator()
	.AddXSocialApiValidators()
	.AddXMediator()
	.AddXSocialApiHandlers(HandlerBehaviors.Validation | HandlerBehaviors.DataUnitOfWork)
	.AddXMinimalEndpointRoutesGenerated();

builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");
builder.Services.AddXSchedulerHealthCheck();

// JWT: issued by TokenService, refused once the account is deleted.
builder.Services
	.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
	.AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
	.Configure<IOptions<SecurityOptions>, DeletedAccounts>((options, security, deleted) =>
	{
		options.MapInboundClaims = false;
		options.TokenValidationParameters = new TokenValidationParameters
		{
			ValidIssuer = security.Value.JwtIssuer,
			ValidateAudience = false,
			IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(security.Value.JwtKey)),
			ClockSkew = TimeSpan.FromSeconds(5),
		};
		options.Events = new JwtBearerEvents
		{
			OnTokenValidated = context =>
			{
				if (!Guid.TryParse(context.Principal?.FindFirstValue("sub"), out Guid id) || deleted.Contains(id))
				{
					context.Fail("The account does not exist.");
				}

				return Task.CompletedTask;
			},
		};
	});
builder.Services.AddAuthorization();

WebApplication app = builder.Build();

await Schema.EnsureAsync(dataSource, CancellationToken.None).ConfigureAwait(false);

app.UseXResultMiddleware();
app.UseXEventContextMiddleware();
app.UseAuthentication();
app.UseAuthorization();
app.MapHealthChecks("/health");
app.UseXMinimalEndpointRoutes();

await app.RunAsync().ConfigureAwait(false);

/// <summary>The entry point, visible to the API tests.</summary>
public partial class Program;
```

- [ ] **Step 6: Run the bootstrap tests**

Run: `bash Samples/build/test.sh "FullyQualifiedName~BootstrapTests"`
Expected: `Passed! - Failed: 0, Passed: 7`. When a registration is missing the host fails to start with the missing service named: add the registration it names (see `Samples/docs/api-events.md` §5 and `api-web.md` §1). `AddXSocialApiEventConsumers` and `AddXSocialApiHandlers` are generated only once the assembly has a consumer or handler: until Tasks 5 and 6 add one, remove the two calls (and their usings), and restore them in Task 5.

- [ ] **Step 7: Commit**

```bash
git add Samples/Social.Api Samples/Social.Api.Tests
git commit -m "Samples: the API bootstrap on PostgreSQL (data, events, scheduler, results, mediator, JWT, health) and the read tables

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 5: Accounts — register, token, profile

**Files:**
- Create: `Samples/Social.Api/Validation/MinimumAgeAttribute.cs`, `Samples/Social.Api/Security/PasswordHasher.cs`, `Samples/Social.Api/Security/TokenService.cs`, `Samples/Social.Api/Security/ClaimsExtensions.cs`, `Samples/Social.Api/Projections/AccountProjection.cs`, `Samples/Social.Api/Features/Accounts/RegisterAccount.cs`, `Samples/Social.Api/Features/Accounts/IssueToken.cs`, `Samples/Social.Api/Features/Accounts/GetMe.cs`, `Samples/Social.Api/Features/Accounts/AccountRoutes.cs`, `Samples/Social.Api/Features/Emails.cs`
- Modify: `Samples/Social.Api/SocialJsonContext.cs`, `Samples/Social.Api/Program.cs` (register `PasswordHasher`, `TokenService`; restore the generated consumer and handler registrations)
- Test: `Samples/Social.Api.Tests/ApiClient.cs`, `Samples/Social.Api.Tests/AccountTests.cs`, `Samples/Social.Api.Tests/MinimumAgeTests.cs`

**Interfaces:**
- Consumes: `UserAccount`, `UserRow`, `SecurityOptions`, `DeletedAccounts`, `IAggregateStore<UserAccount>`, `IDataRepository<UserRow>`.
- Produces:
  - `RegisterAccount : IRequest<Result<AccountDto>>, IRequiresValidation, IRequiresDataUnitOfWork` (body of `POST /accounts`: `Name`, `Email`, `BirthDate`, `Password`)
  - `IssueToken : IRequest<Result<TokenDto>>, IRequiresValidation` (body of `POST /auth/token`: `Email`, `Password`)
  - `GetMe(Guid Caller) : IRequest<Result<AccountDto>>`
  - `sealed class PasswordHasher { ValueTask<string> HashAsync(string password, CancellationToken ct); ValueTask<bool> VerifyAsync(string password, string hash, CancellationToken ct); }`
  - `sealed class TokenService { TokenDto Issue(Guid accountId); }`
  - `static class ClaimsExtensions { Guid CallerId(this ClaimsPrincipal user); }`
  - `static class Emails { string Normalize(string email); }` — trimmed, lower-cased invariant
  - test helper `ApiClient` with `RegisterAsync`, `TokenAsync`, `ForUser(token)` (see Step 1)

- [ ] **Step 1: Write the test helper and the failing account tests**

`Samples/Social.Api.Tests/ApiClient.cs`:

```csharp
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
```

`Samples/Social.Api.Tests/AccountTests.cs`:

```csharp
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Social.Contracts;

namespace Social.Api.Tests;

[Collection("api")]
public sealed class AccountTests(ApiFixture api)
{
	private readonly ApiClient _client = new(api.CreateClient());

	[Fact]
	public async Task Register_Returns201_WithLocationAndTheAccount()
	{
		RegisterAccountBody body = ApiClient.NewAccount();

		using HttpResponseMessage response = await _client.RegisterAsync(body);

		Assert.Equal(HttpStatusCode.Created, response.StatusCode);
		AccountDto account = (await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.AccountDto))!;
		Assert.Equal(body.Email, account.Email);
		Assert.Equal($"/accounts/{account.Id}", response.Headers.Location!.OriginalString);
	}

	[Fact]
	public async Task Register_SameEmailAnyCaseAndSpaces_Is409()
	{
		string email = $"{Guid.NewGuid():N}@Social.Test";
		using HttpResponseMessage first = await _client.RegisterAsync(ApiClient.NewAccount(email: email));
		Assert.Equal(HttpStatusCode.Created, first.StatusCode);

		using HttpResponseMessage second = await _client.RegisterAsync(ApiClient.NewAccount(email: "  " + email.ToUpperInvariant() + " "));

		Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
	}

	[Fact]
	public async Task Register_Eighteen_Today_IsAccepted_Tomorrow_IsRefused()
	{
		DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);

		using HttpResponseMessage adult = await _client.RegisterAsync(ApiClient.NewAccount(birthDate: today.AddYears(-18)));
		using HttpResponseMessage minor = await _client.RegisterAsync(ApiClient.NewAccount(birthDate: today.AddYears(-18).AddDays(1)));

		Assert.Equal(HttpStatusCode.Created, adult.StatusCode);
		Assert.Equal(HttpStatusCode.BadRequest, minor.StatusCode);
		using JsonDocument problem = JsonDocument.Parse(await minor.Content.ReadAsStringAsync());
		Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("BirthDate", out _));
	}

	[Theory]
	[InlineData("", "a@b.co", "correct-horse")]
	[InlineData("Ada", "not-an-email", "correct-horse")]
	[InlineData("Ada", "a@b.co", "short")]
	public async Task Register_InvalidFields_Is400(string name, string email, string password)
	{
		using HttpResponseMessage response = await _client.RegisterAsync(
			new RegisterAccountBody(name, email, new DateOnly(1990, 1, 1), password));

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
	}

	[Fact]
	public async Task Token_WrongPassword_Is401()
	{
		RegisterAccountBody body = ApiClient.NewAccount();
		using HttpResponseMessage created = await _client.RegisterAsync(body);

		using HttpResponseMessage token = await _client.Http.PostAsJsonAsync(
			"/auth/token", new TokenBody(body.Email, "wrong-password"), ContractsJsonContext.Default.TokenBody);

		Assert.Equal(HttpStatusCode.Unauthorized, token.StatusCode);
	}

	[Fact]
	public async Task Me_WithToken_ReturnsTheAccount_WithoutToken_Is401()
	{
		(AccountDto account, string token) = await _client.SignUpAsync();

		using HttpRequestMessage request = _client.Authorized(HttpMethod.Get, "/me", token);
		using HttpResponseMessage me = await _client.Http.SendAsync(request);
		using HttpResponseMessage anonymous = await _client.Http.GetAsync(new Uri("/me", UriKind.Relative));

		Assert.Equal(account, await me.Content.ReadFromJsonAsync(ContractsJsonContext.Default.AccountDto));
		Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
	}
}
```

`Samples/Social.Api.Tests/MinimumAgeTests.cs`:

```csharp
using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

using Social.Api.Validation;

namespace Social.Api.Tests;

public sealed class MinimumAgeTests
{
	[Theory]
	[InlineData("2008-10-06", true)]
	[InlineData("2008-10-07", false)]
	public void Age_IsReadFromTheApiClock(string birthDate, bool valid)
	{
		var clock = new FakeTimeProvider(new DateTimeOffset(2026, 10, 6, 23, 0, 0, TimeSpan.Zero));
		using ServiceProvider services = new ServiceCollection().AddSingleton<TimeProvider>(clock).BuildServiceProvider();
		var context = new ValidationContext(new object(), services, null) { MemberName = "BirthDate" };

		ValidationResult? result = new MinimumAgeAttribute(18).GetValidationResult(DateOnly.Parse(birthDate, System.Globalization.CultureInfo.InvariantCulture), context);

		Assert.Equal(valid, result == ValidationResult.Success);
	}
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `bash Samples/build/test.sh "FullyQualifiedName~AccountTests|FullyQualifiedName~MinimumAgeTests"`
Expected: build error `CS0246: The type or namespace name 'MinimumAgeAttribute' could not be found`.

- [ ] **Step 3: Write the validation attribute, the e-mail rule and the security services**

`Samples/Social.Api/Validation/MinimumAgeAttribute.cs`:

```csharp
using System.ComponentModel.DataAnnotations;

namespace Social.Api.Validation;

/// <summary>The date is a birth date at least <see cref="Years"/> years before today, by the API's
/// <see cref="TimeProvider"/>.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class MinimumAgeAttribute(int years) : ValidationAttribute
{
	public int Years { get; } = years;

	protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
	{
		if (value is not DateOnly birthDate)
		{
			return ValidationResult.Success;
		}

		TimeProvider clock = validationContext.GetService(typeof(TimeProvider)) as TimeProvider ?? TimeProvider.System;
		DateOnly today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
		return birthDate.AddYears(Years) <= today
			? ValidationResult.Success
			: new ValidationResult(
				$"Must be at least {Years} years old.",
				validationContext.MemberName is { } member ? [member] : null);
	}
}
```

`Samples/Social.Api/Features/Emails.cs`:

```csharp
namespace Social.Api.Features;

internal static class Emails
{
	/// <summary>The stored form of an e-mail: trimmed and lower-cased, so the unique index is case-insensitive.</summary>
	public static string Normalize(string email) => email.Trim().ToLowerInvariant();
}
```

`Samples/Social.Api/Security/PasswordHasher.cs`:

```csharp
using Microsoft.Extensions.Options;

namespace Social.Api.Security;

/// <summary>Hashes and verifies passwords with the configured iteration count, as many at a time as there are cores:
/// each call costs the whole PBKDF2 run, and the others requests keep their threads.</summary>
public sealed class PasswordHasher(IOptions<SecurityOptions> options) : IDisposable
{
	private readonly SemaphoreSlim _gate = new(Environment.ProcessorCount);
	private readonly int _iterations = options.Value.PasswordIterations;

	public async ValueTask<string> HashAsync(string password, CancellationToken cancellationToken)
	{
		await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			return System.TextCryptography.HashPassword(password, _iterations);
		}
		finally
		{
			_ = _gate.Release();
		}
	}

	public async ValueTask<bool> VerifyAsync(string password, string hash, CancellationToken cancellationToken)
	{
		await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			return System.TextCryptography.VerifyPassword(password, hash);
		}
		finally
		{
			_ = _gate.Release();
		}
	}

	public void Dispose() => _gate.Dispose();
}
```

`Samples/Social.Api/Security/TokenService.cs`:

```csharp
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
		DateTimeOffset expiresAt = clock.GetUtcNow() + options.Value.TokenLifetime;
		string token = _handler.CreateToken(new SecurityTokenDescriptor
		{
			Issuer = options.Value.JwtIssuer,
			Subject = new ClaimsIdentity([new Claim(JwtRegisteredClaimNames.Sub, accountId.ToString())]),
			Expires = expiresAt.UtcDateTime,
			IssuedAt = clock.GetUtcNow().UtcDateTime,
			SigningCredentials = _credentials,
		});
		return new TokenDto(token, expiresAt);
	}
}
```

`Samples/Social.Api/Security/ClaimsExtensions.cs`:

```csharp
using System.Security.Claims;

namespace Social.Api.Security;

internal static class ClaimsExtensions
{
	/// <summary>The account id of an authenticated caller (claim <c>sub</c>; inbound claims are not mapped).</summary>
	public static Guid CallerId(this ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue("sub")!);
}
```

- [ ] **Step 4: Write the projection and the account features**

`Samples/Social.Api/Projections/AccountProjection.cs`:

```csharp
using System.Data;
using System.Events;

using Social.Api.Domain;
using Social.Api.Persistence;
using Social.Api.Security;

namespace Social.Api.Projections;

/// <summary>Keeps <c>Users</c> in the append's transaction: the unique e-mail index refuses a second account.</summary>
public sealed class AccountProjection(
	IDataRepository<UserRow> users,
	IDataRepository<BlockRow> blocks,
	IDataUnitOfWork unitOfWork,
	DeletedAccounts deleted,
	TimeProvider clock) : IEventConsumer<AccountRegistered>, IEventConsumer<AccountDeleted>
{
	public async Task ConsumeAsync(AccountRegistered @event, CancellationToken cancellationToken = default) =>
		_ = await users.InsertAsync(new UserRow
		{
			Id = @event.StreamId,
			Name = @event.Name,
			Email = @event.Email,
			BirthDate = @event.BirthDate,
			PasswordHash = @event.PasswordHash,
			RegisteredOn = clock.GetUtcNow(),
		}, cancellationToken).ConfigureAwait(false);

	public async Task ConsumeAsync(AccountDeleted @event, CancellationToken cancellationToken = default)
	{
		Guid id = @event.StreamId;
		_ = await blocks.DeleteAsync(DataQuery.For<BlockRow>().Where(row => row.BlockerId == id || row.BlockedId == id).Build(), cancellationToken).ConfigureAwait(false);
		_ = await users.DeleteAsync(DataQuery.For<UserRow>().Where(row => row.Id == id).Build(), cancellationToken).ConfigureAwait(false);
		unitOfWork.CurrentTransaction?.OnCommitted(() => deleted.Add(id));
	}
}
```

`Samples/Social.Api/Features/Accounts/RegisterAccount.cs`:

```csharp
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Events.Domain;
using System.Events.DomainEvents;
using System.Handlers;
using System.Results;

using Npgsql;

using Social.Api.Domain;
using Social.Api.Persistence;
using Social.Api.Security;
using Social.Api.Validation;
using Social.Contracts;

namespace Social.Api.Features.Accounts;

/// <summary>The body of <c>POST /accounts</c>, sent through the mediator.</summary>
public sealed record RegisterAccount : IRequest<Result<AccountDto>>, IRequiresValidation, IRequiresDataUnitOfWork
{
	[Required, StringLength(100, MinimumLength = 1)]
	public string Name { get; init; } = string.Empty;

	[Required, EmailAddress, StringLength(254)]
	public string Email { get; init; } = string.Empty;

	[Required, MinimumAge(18)]
	public DateOnly? BirthDate { get; init; }

	[Required, StringLength(200, MinimumLength = 8)]
	public string Password { get; init; } = string.Empty;
}

public sealed class RegisterAccountHandler(
	IAggregateStore<UserAccount> accounts,
	IDataRepository<UserRow> users,
	PasswordHasher hasher) : IRequestHandler<RegisterAccount, Result<AccountDto>>
{
	public async ValueTask<Result<AccountDto>> HandleAsync(RegisterAccount request, CancellationToken cancellationToken = default)
	{
		string email = Emails.Normalize(request.Email);
		if (await users.ExistsAsync(DataQuery.For<UserRow>().Where(row => row.Email == email).Build(), cancellationToken).ConfigureAwait(false))
		{
			return EmailTaken();
		}

		string hash = await hasher.HashAsync(request.Password, cancellationToken).ConfigureAwait(false);
		UserAccount account = UserAccount.Register(Guid.CreateVersion7(), request.Name.Trim(), email, request.BirthDate!.Value, hash);
		try
		{
			_ = await accounts.AppendAsync(account, cancellationToken).ConfigureAwait(false);
		}
		catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
		{
			return EmailTaken();
		}
		catch (EventStreamConcurrencyException)
		{
			return EmailTaken();
		}

		Result<AccountDto> created = Result.Created(new AccountDto(account.StreamId, account.Name, account.Email, account.BirthDate));
		_ = created.WithLocation(new Uri($"/accounts/{account.StreamId}", UriKind.Relative));
		return created;
	}

	private static Result<AccountDto> EmailTaken() =>
		Result.Conflict<AccountDto>(nameof(RegisterAccount.Email), "The e-mail is already registered.");
}
```

`Samples/Social.Api/Features/Accounts/IssueToken.cs`:

```csharp
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Handlers;
using System.Results;

using Social.Api.Persistence;
using Social.Api.Security;
using Social.Contracts;

namespace Social.Api.Features.Accounts;

/// <summary>The body of <c>POST /auth/token</c>.</summary>
public sealed record IssueToken : IRequest<Result<TokenDto>>, IRequiresValidation
{
	[Required, EmailAddress]
	public string Email { get; init; } = string.Empty;

	[Required]
	public string Password { get; init; } = string.Empty;
}

public sealed class IssueTokenHandler(IDataRepository<UserRow> users, PasswordHasher hasher, TokenService tokens)
	: IRequestHandler<IssueToken, Result<TokenDto>>
{
	public async ValueTask<Result<TokenDto>> HandleAsync(IssueToken request, CancellationToken cancellationToken = default)
	{
		string email = Emails.Normalize(request.Email);
		UserRow? user = await users.QuerySingleOrDefaultAsync(
			DataQuery.For<UserRow>().Where(row => row.Email == email).Build(), cancellationToken).ConfigureAwait(false);

		return user is not null && await hasher.VerifyAsync(request.Password, user.PasswordHash, cancellationToken).ConfigureAwait(false)
			? Result.Success(tokens.Issue(user.Id))
			: Result.Unauthorized<TokenDto>();
	}
}
```

`Samples/Social.Api/Features/Accounts/GetMe.cs`:

```csharp
using System.Data;
using System.Handlers;
using System.Results;

using Social.Api.Persistence;
using Social.Contracts;

namespace Social.Api.Features.Accounts;

public sealed record GetMe(Guid Caller) : IRequest<Result<AccountDto>>;

public sealed class GetMeHandler(IDataRepository<UserRow> users) : IRequestHandler<GetMe, Result<AccountDto>>
{
	public async ValueTask<Result<AccountDto>> HandleAsync(GetMe request, CancellationToken cancellationToken = default)
	{
		Guid id = request.Caller;
		UserRow? user = await users.QuerySingleOrDefaultAsync(
			DataQuery.For<UserRow>().Where(row => row.Id == id).Build(), cancellationToken).ConfigureAwait(false);

		return user is null
			? Result.Unauthorized<AccountDto>()
			: Result.Success(new AccountDto(user.Id, user.Name, user.Email, user.BirthDate));
	}
}
```

`Samples/Social.Api/Features/Accounts/AccountRoutes.cs`:

```csharp
using System.Handlers;
using System.Results;
using System.Security.Claims;

using Microsoft.AspNetCore.Routing;

using Social.Api.Security;
using Social.Contracts;

namespace Social.Api.Features.Accounts;

internal sealed class AccountRoutes : IMinimalEndpointRoute
{
	public void AddRoutes(IEndpointRouteBuilder app)
	{
		app.MapPost("/accounts", (RegisterAccount request, IMediator mediator, CancellationToken cancellationToken) =>
				mediator.SendAsync<RegisterAccount, Result<AccountDto>>(request, cancellationToken))
			.WithXResultSupport();

		app.MapPost("/auth/token", (IssueToken request, IMediator mediator, CancellationToken cancellationToken) =>
				mediator.SendAsync<IssueToken, Result<TokenDto>>(request, cancellationToken))
			.WithXResultSupport();

		RouteGroupBuilder me = app.MapGroup("/me").RequireAuthorization().WithXResultSupport();

		me.MapGet("/", (ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
			mediator.SendAsync<GetMe, Result<AccountDto>>(new GetMe(user.CallerId()), cancellationToken));
	}
}
```

Add to `SocialJsonContext` (above the event entries):

```csharp
[JsonSerializable(typeof(Social.Api.Features.Accounts.RegisterAccount))]
[JsonSerializable(typeof(Social.Api.Features.Accounts.IssueToken))]
[JsonSerializable(typeof(Social.Contracts.AccountDto))]
[JsonSerializable(typeof(Social.Contracts.TokenDto))]
[JsonSerializable(typeof(Result<Social.Contracts.AccountDto>))]
[JsonSerializable(typeof(Result<Social.Contracts.TokenDto>))]
```

In `Program.cs`, after `builder.Services.AddSingleton<DeletedAccounts>();` add:

```csharp
builder.Services.AddSingleton<PasswordHasher>();
builder.Services.AddSingleton<TokenService>();
```

and restore `.AddXSocialApiEventConsumers()` and `.AddXSocialApiHandlers(HandlerBehaviors.Validation | HandlerBehaviors.DataUnitOfWork)` with their usings if Task 4 removed them.

- [ ] **Step 5: Run the tests**

Run: `bash Samples/build/test.sh "FullyQualifiedName~AccountTests|FullyQualifiedName~MinimumAgeTests|FullyQualifiedName~BootstrapTests"`
Expected: `Passed! - Failed: 0`. If the duplicate e-mail test sees 500 instead of 409, the unique violation surfaced as another type: read the 500's `exception` in the log and catch that type in `RegisterAccountHandler`.

- [ ] **Step 6: Commit**

```bash
git add Samples/Social.Api Samples/Social.Api.Tests
git commit -m "Samples: accounts — registration (unique e-mail, age by the API clock, gated hashing), tokens and the profile

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 6: Friendships and notifications

**Files:**
- Create: `Samples/Social.Api/Features/Friendships/FriendshipCommand.cs`, `Samples/Social.Api/Features/Friendships/FriendshipRoutes.cs`, `Samples/Social.Api/Features/Friendships/FriendshipResults.cs`, `Samples/Social.Api/Projections/Names.cs`, `Samples/Social.Api/Projections/FriendshipProjection.cs`, `Samples/Social.Api/Notifications/NotificationRaised.cs`, `Samples/Social.Api/Notifications/NotificationWriter.cs`, `Samples/Social.Api/Features/Queries/ListNotifications.cs`, `Samples/Social.Api/Features/Queries/MarkNotificationsRead.cs`, `Samples/Social.Api/Features/Queries/NotificationRoutes.cs`, `Samples/Social.Api/Features/Paging.cs`
- Modify: `Samples/Social.Api/SocialJsonContext.cs`
- Test: `Samples/Social.Api.Tests/FriendshipTests.cs`, `Samples/Social.Api.Tests/Notifications.cs`

**Interfaces:**
- Consumes: `Friendship`, `FriendshipError`, `PairId`, rows, `IAggregateStore<Friendship>`, `IPendingIntegrationEvents`.
- Produces:
  - `enum FriendshipAction { Request, Accept, Decline, Cancel, End, Block, Unblock }`
  - `FriendshipCommand(Guid Caller, Guid Other, FriendshipAction Action) : IRequest<Result>, IRequiresDataUnitOfWork`
  - routes: `POST|DELETE /users/{id}/friend-request`, `POST /users/{id}/friend-request/accept|decline`, `DELETE /users/{id}/friendship`, `PUT|DELETE /users/{id}/block` → 204, or problem details
  - `static class FriendshipResults { Result From(FriendshipError error); Result Concurrency(); Result UnknownUser(); }`
  - `NotificationRaised : IntegrationEvent { Guid RecipientId; string Kind; Guid OtherUserId; string OtherUserName; }` (`[EventName("Social.NotificationRaised.v1")]`)
  - `ListNotifications : IStreamPagedRequest<NotificationDto>` (`Caller`, `PageSize` 1–100, `After`), `MarkNotificationsRead(Guid Caller) : IRequest<Result>, IRequiresDataUnitOfWork`
  - routes `GET /me/notifications?pageSize&after`, `POST /me/notifications/read`
  - `static class Paging { const int DefaultSize = 20; IAsyncPagedEnumerable<T> Page<T>(IReadOnlyList<T> items, int pageSize, long total, Func<T, Guid> key); }`
  - test helper `Notifications.WaitForAsync(ApiClient client, string token, Func<IReadOnlyList<NotificationDto>, bool> done)`

- [ ] **Step 1: Write the failing friendship tests**

`Samples/Social.Api.Tests/Notifications.cs`:

```csharp
using System.Net.Http.Json;
using System.Text.Json;

using Social.Contracts;

namespace Social.Api.Tests;

internal static class Notifications
{
	/// <summary>Reads the caller's notifications until <paramref name="done"/> holds (the outbox is delivered by the
	/// scheduler, a second or so after the commit), 15 seconds at most.</summary>
	public static async Task<IReadOnlyList<NotificationDto>> WaitForAsync(
		ApiClient client, string token, Func<IReadOnlyList<NotificationDto>, bool> done)
	{
		IReadOnlyList<NotificationDto> notifications = [];
		for (int attempt = 0; attempt < 30; attempt++)
		{
			using HttpRequestMessage request = client.Authorized(HttpMethod.Get, "/me/notifications?pageSize=100", token);
			using HttpResponseMessage response = await client.Http.SendAsync(request);
			_ = response.EnsureSuccessStatusCode();
			using JsonDocument page = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
			notifications = page.RootElement.GetProperty("items").Deserialize(ContractsJsonContext.Default.ListNotificationDto)!;
			if (done(notifications))
			{
				return notifications;
			}

			await Task.Delay(500);
		}

		return notifications;
	}
}
```

Add `[JsonSerializable(typeof(List<NotificationDto>))]`, `[JsonSerializable(typeof(List<UserDto>))]`, `[JsonSerializable(typeof(List<FriendDto>))]` and `[JsonSerializable(typeof(List<FriendRequestDto>))]` to `ContractsJsonContext` (the load client reads the same pages).

`Samples/Social.Api.Tests/FriendshipTests.cs`:

```csharp
using System.Net;

using Social.Contracts;

namespace Social.Api.Tests;

[Collection("api")]
public sealed class FriendshipTests(ApiFixture api)
{
	private readonly ApiClient _client = new(api.CreateClient());

	private Task<HttpStatusCode> Act(HttpMethod method, string path, string token) => _client.SendAsync(method, path, token);

	[Fact]
	public async Task Request_Accept_End_NotifiesEachStep_AndBothOnTheEnd()
	{
		(AccountDto a, string aToken) = await _client.SignUpAsync();
		(AccountDto b, string bToken) = await _client.SignUpAsync();

		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, $"/users/{b.Id}/friend-request", aToken));
		await Notifications.WaitForAsync(_client, bToken, n => n.Any(x => x.Kind == NotificationKinds.FriendRequestReceived && x.OtherUserId == a.Id));
		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, $"/users/{a.Id}/friend-request/accept", bToken));
		await Notifications.WaitForAsync(_client, aToken, n => n.Any(x => x.Kind == NotificationKinds.FriendRequestAccepted && x.OtherUserId == b.Id));
		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Delete, $"/users/{b.Id}/friendship", aToken));

		IReadOnlyList<NotificationDto> forA = await Notifications.WaitForAsync(_client, aToken, n => n.Any(x => x.Kind == NotificationKinds.FriendshipEnded));
		IReadOnlyList<NotificationDto> forB = await Notifications.WaitForAsync(_client, bToken, n => n.Any(x => x.Kind == NotificationKinds.FriendshipEnded));
		Assert.Contains(forA, x => x.Kind == NotificationKinds.FriendshipEnded && x.OtherUserId == b.Id && x.OtherUserName == b.Name);
		Assert.Contains(forB, x => x.Kind == NotificationKinds.FriendshipEnded && x.OtherUserId == a.Id);
		Assert.Single(forB, x => x.Kind == NotificationKinds.FriendshipEnded);
	}

	[Fact]
	public async Task Request_WhileTheReverseIsPending_Is409()
	{
		(AccountDto a, string aToken) = await _client.SignUpAsync();
		(AccountDto b, string bToken) = await _client.SignUpAsync();
		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, $"/users/{b.Id}/friend-request", aToken));

		Assert.Equal(HttpStatusCode.Conflict, await Act(HttpMethod.Post, $"/users/{a.Id}/friend-request", bToken));
	}

	[Fact]
	public async Task Yourself_Is400_UnknownUser_Is404()
	{
		(AccountDto a, string aToken) = await _client.SignUpAsync();

		Assert.Equal(HttpStatusCode.BadRequest, await Act(HttpMethod.Post, $"/users/{a.Id}/friend-request", aToken));
		Assert.Equal(HttpStatusCode.BadRequest, await Act(HttpMethod.Put, $"/users/{a.Id}/block", aToken));
		Assert.Equal(HttpStatusCode.BadRequest, await Act(HttpMethod.Delete, $"/users/{a.Id}/friendship", aToken));
		Assert.Equal(HttpStatusCode.NotFound, await Act(HttpMethod.Post, $"/users/{Guid.CreateVersion7()}/friend-request", aToken));
	}

	[Fact]
	public async Task Block_HidesTheBlocker_AndEndsTheFriendship_WithoutRevealingIt()
	{
		(AccountDto a, string aToken) = await _client.SignUpAsync();
		(AccountDto b, string bToken) = await _client.SignUpAsync();
		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, $"/users/{b.Id}/friend-request", aToken));
		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, $"/users/{a.Id}/friend-request/accept", bToken));

		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Put, $"/users/{b.Id}/block", aToken));

		Assert.Equal(HttpStatusCode.NotFound, await Act(HttpMethod.Post, $"/users/{a.Id}/friend-request", bToken));
		Assert.Equal(HttpStatusCode.Conflict, await Act(HttpMethod.Post, $"/users/{b.Id}/friend-request", aToken));
		IReadOnlyList<NotificationDto> forB = await Notifications.WaitForAsync(_client, bToken, n => n.Any(x => x.Kind == NotificationKinds.FriendshipEnded));
		Assert.Contains(forB, x => x.Kind == NotificationKinds.FriendshipEnded && x.OtherUserId == a.Id);
		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Delete, $"/users/{b.Id}/block", aToken));
		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, $"/users/{a.Id}/friend-request", bToken));
	}

	[Fact]
	public async Task SimultaneousRequests_OnePending_NoServerError()
	{
		(AccountDto a, string aToken) = await _client.SignUpAsync();
		(AccountDto b, string bToken) = await _client.SignUpAsync();

		HttpStatusCode[] statuses = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => i % 2 == 0
			? Act(HttpMethod.Post, $"/users/{b.Id}/friend-request", aToken)
			: Act(HttpMethod.Post, $"/users/{a.Id}/friend-request", bToken)));

		Assert.DoesNotContain(statuses, status => (int)status >= 500);
		Assert.Single(statuses, status => status == HttpStatusCode.NoContent);
		Assert.All(statuses.Where(status => status != HttpStatusCode.NoContent), status => Assert.Equal(HttpStatusCode.Conflict, status));
	}

	[Fact]
	public async Task Notifications_MarkRead_SetsReadOn()
	{
		(AccountDto a, string aToken) = await _client.SignUpAsync();
		(AccountDto b, string bToken) = await _client.SignUpAsync();
		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, $"/users/{b.Id}/friend-request", aToken));
		await Notifications.WaitForAsync(_client, bToken, n => n.Count == 1);

		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, "/me/notifications/read", bToken));

		IReadOnlyList<NotificationDto> read = await Notifications.WaitForAsync(_client, bToken, n => n.All(x => x.ReadOn is not null));
		Assert.All(read, x => Assert.NotNull(x.ReadOn));
	}
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `bash Samples/build/test.sh "FullyQualifiedName~Social.Api.Tests.FriendshipTests"`
Expected: every test fails with `Assert.Equal() Failure: Expected: NoContent, Actual: NotFound` (no friendship routes yet).

- [ ] **Step 3: Write the notification pipeline**

`Samples/Social.Api/Notifications/NotificationRaised.cs`:

```csharp
using System.Events;
using System.Events.IntegrationEvents;

namespace Social.Api.Notifications;

/// <summary>A notification for <see cref="RecipientId"/>, queued in the outbox of the transaction that caused it.</summary>
[EventName("Social.NotificationRaised.v1")]
public sealed record NotificationRaised : IntegrationEvent
{
	public required Guid RecipientId { get; init; }
	public required string Kind { get; init; }
	public required Guid OtherUserId { get; init; }
	public required string OtherUserName { get; init; }
}
```

`Samples/Social.Api/Notifications/NotificationWriter.cs`:

```csharp
using System.Data;
using System.Events;
using System.Events.IntegrationEvents;

using Social.Api.Persistence;

namespace Social.Api.Notifications;

/// <summary>Writes a delivered notification once (the inbox drops a redelivered event).</summary>
public sealed class NotificationWriter(IDataRepository<NotificationRow> notifications)
	: IEventConsumer<NotificationRaised>, IInboxConsumer
{
	public string Consumer => "Social.NotificationWriter";

	public async Task ConsumeAsync(NotificationRaised @event, CancellationToken cancellationToken = default) =>
		_ = await notifications.InsertAsync(new NotificationRow
		{
			Id = @event.EventId,
			UserId = @event.RecipientId,
			Kind = @event.Kind,
			OtherUserId = @event.OtherUserId,
			OtherUserName = @event.OtherUserName,
			OccurredOn = new DateTimeOffset(DateTime.SpecifyKind(@event.OccurredOn, DateTimeKind.Utc)),
		}, cancellationToken).ConfigureAwait(false);
}
```

`Samples/Social.Api/Projections/Names.cs`:

```csharp
using System.Data;

using Social.Api.Persistence;

namespace Social.Api.Projections;

internal static class Names
{
	/// <summary>The name of a user, read in the current transaction.</summary>
	public static async Task<string> OfAsync(this IDataRepository<UserRow> users, Guid id, CancellationToken cancellationToken)
	{
		UserRow? user = await users.QuerySingleOrDefaultAsync(DataQuery.For<UserRow>().Where(row => row.Id == id).Build(), cancellationToken).ConfigureAwait(false);
		return user?.Name ?? string.Empty;
	}
}
```

`Samples/Social.Api/Projections/FriendshipProjection.cs`:

```csharp
using System.Data;
using System.Events;
using System.Events.IntegrationEvents;

using Social.Api.Domain;
using Social.Api.Notifications;
using Social.Api.Persistence;
using Social.Contracts;

namespace Social.Api.Projections;

/// <summary>Keeps <c>Friendships</c> and <c>Blocks</c> in the append's transaction and queues the notifications in its
/// outbox.</summary>
public sealed class FriendshipProjection(
	IDataRepository<FriendshipRow> friendships,
	IDataRepository<BlockRow> blocks,
	IDataRepository<UserRow> users,
	IPendingIntegrationEvents pending,
	TimeProvider clock) :
	IEventConsumer<FriendRequested>,
	IEventConsumer<FriendRequestAccepted>,
	IEventConsumer<FriendRequestDeclined>,
	IEventConsumer<FriendRequestCancelled>,
	IEventConsumer<FriendshipEnded>,
	IEventConsumer<UserBlocked>,
	IEventConsumer<UserUnblocked>,
	IEventConsumer<PairDissolved>
{
	public async Task ConsumeAsync(FriendRequested @event, CancellationToken cancellationToken = default)
	{
		_ = await friendships.InsertAsync(new FriendshipRow
		{
			UserLow = @event.UserLow,
			UserHigh = @event.UserHigh,
			Status = FriendshipRowStatus.Requested,
			RequestedBy = @event.From,
			UpdatedOn = clock.GetUtcNow(),
		}, cancellationToken).ConfigureAwait(false);
		await NotifyAsync(@event.To, NotificationKinds.FriendRequestReceived, @event.From, cancellationToken).ConfigureAwait(false);
	}

	public async Task ConsumeAsync(FriendRequestAccepted @event, CancellationToken cancellationToken = default)
	{
		(Guid low, Guid high) = (@event.UserLow, @event.UserHigh);
		_ = await friendships.UpdateAsync(
			DataQuery.For<FriendshipRow>().Where(row => row.UserLow == low && row.UserHigh == high).Build(),
			DataUpdater.For<FriendshipRow>()
				.SetProperty(row => row.Status, FriendshipRowStatus.Friends)
				.SetProperty(row => row.RequestedBy, (Guid?)null)
				.SetProperty(row => row.UpdatedOn, clock.GetUtcNow()),
			cancellationToken).ConfigureAwait(false);
		await NotifyAsync(Other(@event, @event.By), NotificationKinds.FriendRequestAccepted, @event.By, cancellationToken).ConfigureAwait(false);
	}

	public Task ConsumeAsync(FriendRequestDeclined @event, CancellationToken cancellationToken = default) =>
		RemovePairAsync(@event, cancellationToken);

	public Task ConsumeAsync(FriendRequestCancelled @event, CancellationToken cancellationToken = default) =>
		RemovePairAsync(@event, cancellationToken);

	public async Task ConsumeAsync(FriendshipEnded @event, CancellationToken cancellationToken = default)
	{
		await RemovePairAsync(@event, cancellationToken).ConfigureAwait(false);
		await NotifyEndedAsync(@event, cancellationToken).ConfigureAwait(false);
	}

	public async Task ConsumeAsync(UserBlocked @event, CancellationToken cancellationToken = default)
	{
		await RemovePairAsync(@event, cancellationToken).ConfigureAwait(false);
		_ = await blocks.InsertAsync(new BlockRow { BlockerId = @event.Blocker, BlockedId = @event.Blocked }, cancellationToken).ConfigureAwait(false);
		if (@event.EndedFriendship)
		{
			await NotifyEndedAsync(@event, cancellationToken).ConfigureAwait(false);
		}
	}

	public async Task ConsumeAsync(UserUnblocked @event, CancellationToken cancellationToken = default)
	{
		(Guid blocker, Guid blocked) = (@event.Blocker, @event.Blocked);
		_ = await blocks.DeleteAsync(
			DataQuery.For<BlockRow>().Where(row => row.BlockerId == blocker && row.BlockedId == blocked).Build(),
			cancellationToken).ConfigureAwait(false);
	}

	public async Task ConsumeAsync(PairDissolved @event, CancellationToken cancellationToken = default)
	{
		await RemovePairAsync(@event, cancellationToken).ConfigureAwait(false);
		(Guid low, Guid high) = (@event.UserLow, @event.UserHigh);
		_ = await blocks.DeleteAsync(
			DataQuery.For<BlockRow>().Where(row =>
				(row.BlockerId == low && row.BlockedId == high) || (row.BlockerId == high && row.BlockedId == low)).Build(),
			cancellationToken).ConfigureAwait(false);
		if (@event.WereFriends)
		{
			await NotifyAsync(Other(@event, @event.DeletedUser), NotificationKinds.FriendAccountDeleted, @event.DeletedUser, cancellationToken).ConfigureAwait(false);
		}
	}

	private static Guid Other(FriendshipEvent @event, Guid one) => one == @event.UserLow ? @event.UserHigh : @event.UserLow;

	private async Task RemovePairAsync(FriendshipEvent @event, CancellationToken cancellationToken)
	{
		(Guid low, Guid high) = (@event.UserLow, @event.UserHigh);
		_ = await friendships.DeleteAsync(
			DataQuery.For<FriendshipRow>().Where(row => row.UserLow == low && row.UserHigh == high).Build(),
			cancellationToken).ConfigureAwait(false);
	}

	private async Task NotifyEndedAsync(FriendshipEvent @event, CancellationToken cancellationToken)
	{
		await NotifyAsync(@event.UserLow, NotificationKinds.FriendshipEnded, @event.UserHigh, cancellationToken).ConfigureAwait(false);
		await NotifyAsync(@event.UserHigh, NotificationKinds.FriendshipEnded, @event.UserLow, cancellationToken).ConfigureAwait(false);
	}

	private async Task NotifyAsync(Guid recipient, string kind, Guid other, CancellationToken cancellationToken) =>
		pending.Add(new NotificationRaised
		{
			RecipientId = recipient,
			Kind = kind,
			OtherUserId = other,
			OtherUserName = await users.OfAsync(other, cancellationToken).ConfigureAwait(false),
		});
}
```

- [ ] **Step 4: Write the friendship command, its result mapping and routes**

`Samples/Social.Api/Features/Friendships/FriendshipResults.cs`:

```csharp
using System.Net;
using System.Results;

using Social.Api.Domain;

namespace Social.Api.Features.Friendships;

internal static class FriendshipResults
{
	public static Result From(FriendshipError error) => error switch
	{
		FriendshipError.None => Result.NoContent(),
		FriendshipError.Self => Result.Failure(HttpStatusCode.BadRequest).WithError("id", "You cannot do this with yourself."),
		FriendshipError.BlockedByOther => UnknownUser(),
		FriendshipError.AlreadyRequested => Conflict("A request to this user is already pending."),
		FriendshipError.ReversePending => Conflict("This user already asked you: accept the request instead."),
		FriendshipError.AlreadyFriends => Conflict("You are already friends."),
		FriendshipError.YouBlocked => Conflict("You blocked this user: unblock first."),
		FriendshipError.NoPendingRequest => Conflict("There is no pending request."),
		FriendshipError.NotRecipient => Conflict("Only the recipient answers a request."),
		FriendshipError.NotSender => Conflict("Only the sender cancels a request."),
		FriendshipError.NotFriends => Conflict("You are not friends."),
		FriendshipError.AlreadyBlocked => Conflict("This user is already blocked."),
		FriendshipError.NotBlocked => Conflict("This user is not blocked."),
		_ => throw new ArgumentOutOfRangeException(nameof(error), error, null),
	};

	public static Result UnknownUser() => Result.NotFound("id", "No such user.");

	/// <summary>Another request changed the pair first: the client sends the same request again.</summary>
	public static Result Concurrency()
	{
		Result conflict = Result.Conflict("friendship", "The friendship changed at the same time; try again.");
		_ = conflict.WithHeader("Retry-After", "0").WithExtension("retryable", "true");
		return conflict;
	}

	private static Result Conflict(string message) => Result.Conflict("friendship", message);
}
```

`Samples/Social.Api/Features/Friendships/FriendshipCommand.cs`:

```csharp
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Events.Domain;
using System.Events.DomainEvents;
using System.Handlers;
using System.Results;

using Npgsql;

using Social.Api.Domain;
using Social.Api.Persistence;

namespace Social.Api.Features.Friendships;

public enum FriendshipAction
{
	Request,
	Accept,
	Decline,
	Cancel,
	End,
	Block,
	Unblock,
}

/// <summary>What <see cref="Caller"/> does to the pair it forms with <see cref="Other"/>.</summary>
public sealed record FriendshipCommand(Guid Caller, Guid Other, FriendshipAction Action) : IRequest<Result>, IRequiresDataUnitOfWork;

public sealed class FriendshipCommandHandler(IAggregateStore<Friendship> pairs, IDataRepository<UserRow> users)
	: IRequestHandler<FriendshipCommand, Result>
{
	public async ValueTask<Result> HandleAsync(FriendshipCommand request, CancellationToken cancellationToken = default)
	{
		(Guid caller, Guid other) = (request.Caller, request.Other);
		if (caller != other
			&& !await users.ExistsAsync(DataQuery.For<UserRow>().Where(row => row.Id == other).Build(), cancellationToken).ConfigureAwait(false))
		{
			return FriendshipResults.UnknownUser();
		}

		Friendship pair = await LoadAsync(caller, other, cancellationToken).ConfigureAwait(false);
		FriendshipError error = request.Action switch
		{
			FriendshipAction.Request => pair.Request(caller, other),
			FriendshipAction.Accept => pair.Accept(caller),
			FriendshipAction.Decline => pair.Decline(caller),
			FriendshipAction.Cancel => pair.Cancel(caller),
			FriendshipAction.End => caller == other ? FriendshipError.Self : pair.End(caller),
			FriendshipAction.Block => pair.Block(caller, other),
			FriendshipAction.Unblock => pair.Unblock(caller, other),
			_ => throw new ArgumentOutOfRangeException(nameof(request), request.Action, null),
		};

		if (error != FriendshipError.None)
		{
			return FriendshipResults.From(error);
		}

		try
		{
			_ = await pairs.AppendAsync(pair, cancellationToken).ConfigureAwait(false);
		}
		catch (EventStreamConcurrencyException)
		{
			return FriendshipResults.Concurrency();
		}
		catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
		{
			return FriendshipResults.Concurrency();
		}

		return Result.NoContent();
	}

	private async Task<Friendship> LoadAsync(Guid a, Guid b, CancellationToken cancellationToken)
	{
		if (a == b)
		{
			return Friendship.Create(CreateArgs.Empty);
		}

		try
		{
			return await pairs.ReadAsync(PairId.For(a, b), cancellationToken).ConfigureAwait(false);
		}
		catch (ValidationException)
		{
			return Friendship.Create(CreateArgs.Empty);
		}
	}
}
```

`Samples/Social.Api/Features/Friendships/FriendshipRoutes.cs`:

```csharp
using System.Handlers;
using System.Results;
using System.Security.Claims;

using Microsoft.AspNetCore.Routing;

using Social.Api.Security;

namespace Social.Api.Features.Friendships;

internal sealed class FriendshipRoutes : IMinimalEndpointRoute
{
	public void AddRoutes(IEndpointRouteBuilder app)
	{
		RouteGroupBuilder users = app.MapGroup("/users/{id:guid}").RequireAuthorization().WithXResultSupport();

		users.MapPost("/friend-request", (Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
			mediator.SendAsync<FriendshipCommand, Result>(new FriendshipCommand(user.CallerId(), id, FriendshipAction.Request), cancellationToken));
		users.MapDelete("/friend-request", (Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
			mediator.SendAsync<FriendshipCommand, Result>(new FriendshipCommand(user.CallerId(), id, FriendshipAction.Cancel), cancellationToken));
		users.MapPost("/friend-request/accept", (Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
			mediator.SendAsync<FriendshipCommand, Result>(new FriendshipCommand(user.CallerId(), id, FriendshipAction.Accept), cancellationToken));
		users.MapPost("/friend-request/decline", (Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
			mediator.SendAsync<FriendshipCommand, Result>(new FriendshipCommand(user.CallerId(), id, FriendshipAction.Decline), cancellationToken));
		users.MapDelete("/friendship", (Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
			mediator.SendAsync<FriendshipCommand, Result>(new FriendshipCommand(user.CallerId(), id, FriendshipAction.End), cancellationToken));
		users.MapPut("/block", (Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
			mediator.SendAsync<FriendshipCommand, Result>(new FriendshipCommand(user.CallerId(), id, FriendshipAction.Block), cancellationToken));
		users.MapDelete("/block", (Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
			mediator.SendAsync<FriendshipCommand, Result>(new FriendshipCommand(user.CallerId(), id, FriendshipAction.Unblock), cancellationToken));
	}
}
```

- [ ] **Step 5: Write the paging helper and the notification queries**

`Samples/Social.Api/Features/Paging.cs`:

```csharp
namespace Social.Api.Features;

internal static class Paging
{
	public const int DefaultSize = 20;
	public const int MaxSize = 100;

	/// <summary>One page of a keyset-paged list: the continuation token is the key of the last item when the page is
	/// full, and the next page starts after it.</summary>
	public static IAsyncPagedEnumerable<T> Page<T>(IReadOnlyList<T> items, int pageSize, long total, Func<T, Guid> key)
	{
		string? continuation = items.Count == pageSize ? key(items[^1]).ToString() : null;
		Pagination pagination = Pagination.Create(pageSize, currentPage: 1, continuation, checked((int)total));
		return items.ToAsyncEnumerable().ToAsyncPagedEnumerable(pagination);
	}
}
```

`Samples/Social.Api/Features/Queries/ListNotifications.cs`:

```csharp
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Data.Common;
using System.Handlers;

using Social.Api.Persistence;
using Social.Contracts;

namespace Social.Api.Features.Queries;

public sealed record ListNotifications : IStreamPagedRequest<NotificationDto>, IRequiresValidation
{
	public Guid Caller { get; init; }

	[Range(1, Paging.MaxSize)]
	public int PageSize { get; init; } = Paging.DefaultSize;

	public Guid? After { get; init; }
}

public sealed class ListNotificationsHandler(IDataRepository<NotificationRow> notifications)
	: IStreamPagedRequestHandler<ListNotifications, NotificationDto>
{
	private const string PageSql = """
		SELECT "Id", "Kind", "OtherUserId", "OtherUserName", "OccurredOn", "ReadOn" FROM "Social"."Notifications"
		WHERE "UserId" = @me AND "Id" > @after ORDER BY "Id" LIMIT @size
		""";
	private const string CountSql = """SELECT count(*) FROM "Social"."Notifications" WHERE "UserId" = @me""";

	public IAsyncPagedEnumerable<NotificationDto> HandleAsync(ListNotifications request, CancellationToken cancellationToken = default) =>
		AsyncPagedEnumerable.Create(async ct =>
		{
			SqlParameter[] page =
			[
				new() { Name = "me", Value = request.Caller },
				new() { Name = "after", Value = request.After ?? Guid.Empty },
				new() { Name = "size", Value = request.PageSize },
			];
			List<NotificationDto> items = await notifications.QueryRawAsync(PageSql, static (DbDataReader row) => new NotificationDto(
				row.GetGuid(0), row.GetString(1), row.GetGuid(2), row.GetString(3),
				row.GetFieldValue<DateTimeOffset>(4), row.IsDBNull(5) ? null : row.GetFieldValue<DateTimeOffset>(5)),
				page, ct).ToListAsync(ct).ConfigureAwait(false);
			long total = await notifications.QueryRawAsync<long>(CountSql, [new SqlParameter { Name = "me", Value = request.Caller }], ct)
				.FirstAsync(ct).ConfigureAwait(false);
			return Paging.Page(items, request.PageSize, total, static item => item.Id);
		});
}
```

`Samples/Social.Api/Features/Queries/MarkNotificationsRead.cs`:

```csharp
using System.Data;
using System.Handlers;
using System.Results;

using Social.Api.Persistence;

namespace Social.Api.Features.Queries;

public sealed record MarkNotificationsRead(Guid Caller) : IRequest<Result>, IRequiresDataUnitOfWork;

public sealed class MarkNotificationsReadHandler(IDataRepository<NotificationRow> notifications, TimeProvider clock)
	: IRequestHandler<MarkNotificationsRead, Result>
{
	public async ValueTask<Result> HandleAsync(MarkNotificationsRead request, CancellationToken cancellationToken = default)
	{
		Guid me = request.Caller;
		_ = await notifications.UpdateAsync(
			DataQuery.For<NotificationRow>().Where(row => row.UserId == me && row.ReadOn == null).Build(),
			DataUpdater.For<NotificationRow>().SetProperty(row => row.ReadOn, (DateTimeOffset?)clock.GetUtcNow()),
			cancellationToken).ConfigureAwait(false);
		return Result.NoContent();
	}
}
```

`Samples/Social.Api/Features/Queries/NotificationRoutes.cs`:

```csharp
using System.Handlers;
using System.Results;
using System.Security.Claims;

using Microsoft.AspNetCore.Routing;

using Social.Api.Security;
using Social.Contracts;

namespace Social.Api.Features.Queries;

internal sealed class NotificationRoutes : IMinimalEndpointRoute
{
	public void AddRoutes(IEndpointRouteBuilder app)
	{
		app.MapGet("/me/notifications", (int? pageSize, Guid? after, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
				mediator.CreateStreamPagedAsync<ListNotifications, NotificationDto>(
					new ListNotifications { Caller = user.CallerId(), PageSize = pageSize ?? Paging.DefaultSize, After = after }, cancellationToken))
			.RequireAuthorization()
			.WithXAsyncPagedSupport<NotificationDto>();

		app.MapPost("/me/notifications/read", (ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
				mediator.SendAsync<MarkNotificationsRead, Result>(new MarkNotificationsRead(user.CallerId()), cancellationToken))
			.RequireAuthorization()
			.WithXResultSupport();
	}
}
```

Add to `SocialJsonContext`:

```csharp
[JsonSerializable(typeof(Social.Api.Notifications.NotificationRaised))]
[JsonSerializable(typeof(Social.Contracts.NotificationDto))]
[JsonSerializable(typeof(IAsyncPagedEnumerable<Social.Contracts.NotificationDto>))]
```

- [ ] **Step 6: Run the tests**

Run: `bash Samples/build/test.sh "FullyQualifiedName~Social.Api.Tests"`
Expected: `Passed! - Failed: 0`. If `SimultaneousRequests_OnePending_NoServerError` shows a 500, read the exception in `.test.log`: a store exception other than `EventStreamConcurrencyException` or a unique violation (for example a `DBConcurrencyException`) needs the same mapping in `FriendshipCommandHandler`.

- [ ] **Step 7: Commit**

```bash
git add Samples
git commit -m "Samples: friendships — requests, answers, ends and blocks on the pair stream, read tables and notifications through the outbox and the inbox

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 7: User, friend and request lists

**Files:**
- Create: `Samples/Social.Api/Features/Queries/ListUsers.cs`, `GetUser.cs`, `ListFriends.cs`, `ListFriendRequests.cs`, `UserRoutes.cs`
- Modify: `Samples/Social.Api/SocialJsonContext.cs`
- Test: `Samples/Social.Api.Tests/QueryTests.cs`

**Interfaces:**
- Consumes: `Paging`, rows, `ClaimsExtensions.CallerId`.
- Produces: `GET /users?pageSize&after` (`ListUsers : IStreamPagedRequest<UserDto>`), `GET /users/{id}` (`GetUser(Guid Caller, Guid Id) : IRequest<Result<UserDto>>`), `GET /me/friends?pageSize&after` (`ListFriends : IStreamPagedRequest<FriendDto>`), `GET /me/friend-requests?direction&pageSize&after` (`ListFriendRequests : IStreamPagedRequest<FriendRequestDto>`, `Direction` `incoming` or `outgoing`).

- [ ] **Step 1: Write the failing query tests**

`Samples/Social.Api.Tests/QueryTests.cs`:

```csharp
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Social.Contracts;

namespace Social.Api.Tests;

[Collection("api")]
public sealed class QueryTests(ApiFixture api)
{
	private readonly ApiClient _client = new(api.CreateClient());

	private async Task<(List<T> Items, string? Next)> PageAsync<T>(string path, string token, System.Text.Json.Serialization.Metadata.JsonTypeInfo<List<T>> info)
	{
		using HttpRequestMessage request = _client.Authorized(HttpMethod.Get, path, token);
		using HttpResponseMessage response = await _client.Http.SendAsync(request);
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		using JsonDocument page = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
		JsonElement pagination = page.RootElement.GetProperty("pagination");
		string? next = pagination.GetProperty("ContinuationToken").GetString();
		return (page.RootElement.GetProperty("items").Deserialize(info)!, next);
	}

	private async Task<List<UserDto>> AllUsersAsync(string token)
	{
		List<UserDto> all = [];
		string? after = null;
		do
		{
			(List<UserDto> items, string? next) = await PageAsync($"/users?pageSize=100{(after is null ? "" : "&after=" + after)}", token, ContractsJsonContext.Default.ListUserDto);
			all.AddRange(items);
			after = next;
		}
		while (after is not null);
		return all;
	}

	[Fact]
	public async Task Users_ListsOthers_NotMe_NotThoseWhoBlockedMe()
	{
		(AccountDto me, string meToken) = await _client.SignUpAsync();
		(AccountDto friendly, _) = await _client.SignUpAsync();
		(AccountDto blocker, string blockerToken) = await _client.SignUpAsync();
		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Put, $"/users/{me.Id}/block", blockerToken));

		List<UserDto> users = await AllUsersAsync(meToken);

		Assert.Contains(users, user => user.Id == friendly.Id);
		Assert.DoesNotContain(users, user => user.Id == me.Id);
		Assert.DoesNotContain(users, user => user.Id == blocker.Id);
		Assert.Equal(HttpStatusCode.NotFound, await _client.SendAsync(HttpMethod.Get, $"/users/{blocker.Id}", meToken));
		Assert.Equal(HttpStatusCode.OK, await _client.SendAsync(HttpMethod.Get, $"/users/{friendly.Id}", meToken));
	}

	[Theory]
	[InlineData(0)]
	[InlineData(101)]
	public async Task Users_PageSizeOutOfRange_Is400(int pageSize)
	{
		(_, string token) = await _client.SignUpAsync();

		Assert.Equal(HttpStatusCode.BadRequest, await _client.SendAsync(HttpMethod.Get, $"/users?pageSize={pageSize}", token));
	}

	[Fact]
	public async Task Users_AfterTheLastId_IsAnEmptyPage()
	{
		(_, string token) = await _client.SignUpAsync();

		(List<UserDto> items, string? next) = await PageAsync($"/users?after={Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff")}", token, ContractsJsonContext.Default.ListUserDto);

		Assert.Empty(items);
		Assert.Null(next);
	}

	[Fact]
	public async Task FriendsAndRequests_AreListedOnBothSides()
	{
		(AccountDto a, string aToken) = await _client.SignUpAsync();
		(AccountDto b, string bToken) = await _client.SignUpAsync();
		(AccountDto c, string cToken) = await _client.SignUpAsync();
		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Post, $"/users/{b.Id}/friend-request", aToken));
		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Post, $"/users/{a.Id}/friend-request/accept", bToken));
		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Post, $"/users/{a.Id}/friend-request", cToken));

		(List<FriendDto> aFriends, _) = await PageAsync("/me/friends", aToken, ContractsJsonContext.Default.ListFriendDto);
		(List<FriendDto> bFriends, _) = await PageAsync("/me/friends", bToken, ContractsJsonContext.Default.ListFriendDto);
		(List<FriendRequestDto> incoming, _) = await PageAsync("/me/friend-requests?direction=incoming", aToken, ContractsJsonContext.Default.ListFriendRequestDto);
		(List<FriendRequestDto> outgoing, _) = await PageAsync("/me/friend-requests?direction=outgoing", cToken, ContractsJsonContext.Default.ListFriendRequestDto);

		Assert.Equal(b.Id, Assert.Single(aFriends).Id);
		Assert.Equal(a.Id, Assert.Single(bFriends).Id);
		Assert.Equal(c.Id, Assert.Single(incoming).UserId);
		Assert.Equal(a.Id, Assert.Single(outgoing).UserId);
	}
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `bash Samples/build/test.sh "FullyQualifiedName~QueryTests"`
Expected: failures `Expected: OK, Actual: NotFound` (no `/users` route).

- [ ] **Step 3: Write the queries**

`Samples/Social.Api/Features/Queries/ListUsers.cs`:

```csharp
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Data.Common;
using System.Handlers;

using Social.Api.Persistence;
using Social.Contracts;

namespace Social.Api.Features.Queries;

public sealed record ListUsers : IStreamPagedRequest<UserDto>, IRequiresValidation
{
	public Guid Caller { get; init; }

	[Range(1, Paging.MaxSize)]
	public int PageSize { get; init; } = Paging.DefaultSize;

	public Guid? After { get; init; }
}

public sealed class ListUsersHandler(IDataRepository<UserRow> users) : IStreamPagedRequestHandler<ListUsers, UserDto>
{
	private const string Visible = """
		FROM "Social"."Users" u
		WHERE u."Id" <> @me
		AND NOT EXISTS (SELECT 1 FROM "Social"."Blocks" b WHERE b."BlockerId" = u."Id" AND b."BlockedId" = @me)
		""";
	private const string PageSql = "SELECT u.\"Id\", u.\"Name\" " + Visible + " AND u.\"Id\" > @after ORDER BY u.\"Id\" LIMIT @size";
	private const string CountSql = "SELECT count(*) " + Visible;

	public IAsyncPagedEnumerable<UserDto> HandleAsync(ListUsers request, CancellationToken cancellationToken = default) =>
		AsyncPagedEnumerable.Create(async ct =>
		{
			List<UserDto> items = await users.QueryRawAsync(PageSql, static (DbDataReader row) => new UserDto(row.GetGuid(0), row.GetString(1)),
				[
					new SqlParameter { Name = "me", Value = request.Caller },
					new SqlParameter { Name = "after", Value = request.After ?? Guid.Empty },
					new SqlParameter { Name = "size", Value = request.PageSize },
				], ct).ToListAsync(ct).ConfigureAwait(false);
			long total = await users.QueryRawAsync<long>(CountSql, [new SqlParameter { Name = "me", Value = request.Caller }], ct)
				.FirstAsync(ct).ConfigureAwait(false);
			return Paging.Page(items, request.PageSize, total, static user => user.Id);
		});
}
```

`Samples/Social.Api/Features/Queries/GetUser.cs`:

```csharp
using System.Data;
using System.Data.Common;
using System.Handlers;
using System.Results;

using Social.Api.Persistence;
using Social.Contracts;

namespace Social.Api.Features.Queries;

public sealed record GetUser(Guid Caller, Guid Id) : IRequest<Result<UserDto>>;

public sealed class GetUserHandler(IDataRepository<UserRow> users) : IRequestHandler<GetUser, Result<UserDto>>
{
	private const string Sql = """
		SELECT u."Id", u."Name" FROM "Social"."Users" u
		WHERE u."Id" = @id
		AND NOT EXISTS (SELECT 1 FROM "Social"."Blocks" b WHERE b."BlockerId" = u."Id" AND b."BlockedId" = @me)
		""";

	public async ValueTask<Result<UserDto>> HandleAsync(GetUser request, CancellationToken cancellationToken = default)
	{
		UserDto? user = await users.QueryRawAsync(Sql, static (DbDataReader row) => new UserDto(row.GetGuid(0), row.GetString(1)),
			[new SqlParameter { Name = "id", Value = request.Id }, new SqlParameter { Name = "me", Value = request.Caller }],
			cancellationToken).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
		return user is null ? Result.NotFound<UserDto>("id", "No such user.") : Result.Success(user);
	}
}
```

`Samples/Social.Api/Features/Queries/ListFriends.cs`:

```csharp
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Data.Common;
using System.Handlers;

using Social.Api.Persistence;
using Social.Contracts;

namespace Social.Api.Features.Queries;

public sealed record ListFriends : IStreamPagedRequest<FriendDto>, IRequiresValidation
{
	public Guid Caller { get; init; }

	[Range(1, Paging.MaxSize)]
	public int PageSize { get; init; } = Paging.DefaultSize;

	public Guid? After { get; init; }
}

public sealed class ListFriendsHandler(IDataRepository<FriendshipRow> friendships) : IStreamPagedRequestHandler<ListFriends, FriendDto>
{
	private const string Friends = """
		FROM "Social"."Friendships" f
		JOIN "Social"."Users" u ON u."Id" = CASE WHEN f."UserLow" = @me THEN f."UserHigh" ELSE f."UserLow" END
		WHERE (f."UserLow" = @me OR f."UserHigh" = @me) AND f."Status" = 'friends'
		""";
	private const string PageSql = "SELECT u.\"Id\", u.\"Name\", f.\"UpdatedOn\" " + Friends + " AND u.\"Id\" > @after ORDER BY u.\"Id\" LIMIT @size";
	private const string CountSql = "SELECT count(*) " + Friends;

	public IAsyncPagedEnumerable<FriendDto> HandleAsync(ListFriends request, CancellationToken cancellationToken = default) =>
		AsyncPagedEnumerable.Create(async ct =>
		{
			List<FriendDto> items = await friendships.QueryRawAsync(PageSql,
				static (DbDataReader row) => new FriendDto(row.GetGuid(0), row.GetString(1), row.GetFieldValue<DateTimeOffset>(2)),
				[
					new SqlParameter { Name = "me", Value = request.Caller },
					new SqlParameter { Name = "after", Value = request.After ?? Guid.Empty },
					new SqlParameter { Name = "size", Value = request.PageSize },
				], ct).ToListAsync(ct).ConfigureAwait(false);
			long total = await friendships.QueryRawAsync<long>(CountSql, [new SqlParameter { Name = "me", Value = request.Caller }], ct)
				.FirstAsync(ct).ConfigureAwait(false);
			return Paging.Page(items, request.PageSize, total, static friend => friend.Id);
		});
}
```

`Samples/Social.Api/Features/Queries/ListFriendRequests.cs`:

```csharp
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Data.Common;
using System.Handlers;

using Social.Api.Persistence;
using Social.Contracts;

namespace Social.Api.Features.Queries;

public sealed record ListFriendRequests : IStreamPagedRequest<FriendRequestDto>, IRequiresValidation
{
	public Guid Caller { get; init; }

	[Required, AllowedValues(FriendRequestDirections.Incoming, FriendRequestDirections.Outgoing)]
	public string Direction { get; init; } = FriendRequestDirections.Incoming;

	[Range(1, Paging.MaxSize)]
	public int PageSize { get; init; } = Paging.DefaultSize;

	public Guid? After { get; init; }
}

public sealed class ListFriendRequestsHandler(IDataRepository<FriendshipRow> friendships)
	: IStreamPagedRequestHandler<ListFriendRequests, FriendRequestDto>
{
	// Incoming: requested by the other user; outgoing: requested by me.
	private const string Pending = """
		FROM "Social"."Friendships" f
		JOIN "Social"."Users" u ON u."Id" = CASE WHEN f."UserLow" = @me THEN f."UserHigh" ELSE f."UserLow" END
		WHERE (f."UserLow" = @me OR f."UserHigh" = @me) AND f."Status" = 'requested'
		AND ((@incoming AND f."RequestedBy" <> @me) OR (NOT @incoming AND f."RequestedBy" = @me))
		""";
	private const string PageSql = "SELECT u.\"Id\", u.\"Name\", f.\"UpdatedOn\" " + Pending + " AND u.\"Id\" > @after ORDER BY u.\"Id\" LIMIT @size";
	private const string CountSql = "SELECT count(*) " + Pending;

	public IAsyncPagedEnumerable<FriendRequestDto> HandleAsync(ListFriendRequests request, CancellationToken cancellationToken = default) =>
		AsyncPagedEnumerable.Create(async ct =>
		{
			bool incoming = request.Direction == FriendRequestDirections.Incoming;
			string direction = request.Direction;
			List<FriendRequestDto> items = await friendships.QueryRawAsync(PageSql,
				(DbDataReader row) => new FriendRequestDto(row.GetGuid(0), row.GetString(1), direction, row.GetFieldValue<DateTimeOffset>(2)),
				[
					new SqlParameter { Name = "me", Value = request.Caller },
					new SqlParameter { Name = "incoming", Value = incoming },
					new SqlParameter { Name = "after", Value = request.After ?? Guid.Empty },
					new SqlParameter { Name = "size", Value = request.PageSize },
				], ct).ToListAsync(ct).ConfigureAwait(false);
			long total = await friendships.QueryRawAsync<long>(CountSql,
				[new SqlParameter { Name = "me", Value = request.Caller }, new SqlParameter { Name = "incoming", Value = incoming }], ct)
				.FirstAsync(ct).ConfigureAwait(false);
			return Paging.Page(items, request.PageSize, total, static item => item.UserId);
		});
}
```

`Samples/Social.Api/Features/Queries/UserRoutes.cs`:

```csharp
using System.Handlers;
using System.Results;
using System.Security.Claims;

using Microsoft.AspNetCore.Routing;

using Social.Api.Security;
using Social.Contracts;

namespace Social.Api.Features.Queries;

internal sealed class UserRoutes : IMinimalEndpointRoute
{
	public void AddRoutes(IEndpointRouteBuilder app)
	{
		app.MapGet("/users", (int? pageSize, Guid? after, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
				mediator.CreateStreamPagedAsync<ListUsers, UserDto>(
					new ListUsers { Caller = user.CallerId(), PageSize = pageSize ?? Paging.DefaultSize, After = after }, cancellationToken))
			.RequireAuthorization()
			.WithXAsyncPagedSupport<UserDto>();

		app.MapGet("/users/{id:guid}", (Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
				mediator.SendAsync<GetUser, Result<UserDto>>(new GetUser(user.CallerId(), id), cancellationToken))
			.RequireAuthorization()
			.WithXResultSupport();

		app.MapGet("/me/friends", (int? pageSize, Guid? after, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
				mediator.CreateStreamPagedAsync<ListFriends, FriendDto>(
					new ListFriends { Caller = user.CallerId(), PageSize = pageSize ?? Paging.DefaultSize, After = after }, cancellationToken))
			.RequireAuthorization()
			.WithXAsyncPagedSupport<FriendDto>();

		app.MapGet("/me/friend-requests", (string? direction, int? pageSize, Guid? after, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
				mediator.CreateStreamPagedAsync<ListFriendRequests, FriendRequestDto>(
					new ListFriendRequests
					{
						Caller = user.CallerId(),
						Direction = direction ?? FriendRequestDirections.Incoming,
						PageSize = pageSize ?? Paging.DefaultSize,
						After = after,
					}, cancellationToken))
			.RequireAuthorization()
			.WithXAsyncPagedSupport<FriendRequestDto>();
	}
}
```

Add to `SocialJsonContext`:

```csharp
[JsonSerializable(typeof(Social.Contracts.UserDto))]
[JsonSerializable(typeof(Social.Contracts.FriendDto))]
[JsonSerializable(typeof(Social.Contracts.FriendRequestDto))]
[JsonSerializable(typeof(Result<Social.Contracts.UserDto>))]
[JsonSerializable(typeof(IAsyncPagedEnumerable<Social.Contracts.UserDto>))]
[JsonSerializable(typeof(IAsyncPagedEnumerable<Social.Contracts.FriendDto>))]
[JsonSerializable(typeof(IAsyncPagedEnumerable<Social.Contracts.FriendRequestDto>))]
```

- [ ] **Step 4: Run the tests**

Run: `bash Samples/build/test.sh "FullyQualifiedName~Social.Api.Tests"`
Expected: `Passed! - Failed: 0`. A 500 on a paged route whose message says "No JsonTypeInfo registered" names the type to add to `SocialJsonContext`.

- [ ] **Step 5: Commit**

```bash
git add Samples
git commit -m "Samples: keyset-paged lists of users (blockers hidden), friends, friend requests and notifications

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 8: Account deletion

**Files:**
- Create: `Samples/Social.Api/Features/Accounts/DeleteAccount.cs`
- Modify: `Samples/Social.Api/Features/Accounts/AccountRoutes.cs` (add `DELETE /me`)
- Test: `Samples/Social.Api.Tests/DeletionTests.cs`

**Interfaces:**
- Consumes: `IAggregateStore<UserAccount>`, `IAggregateStore<Friendship>`, `PairId`, `FriendshipRow`, `BlockRow`, `AccountProjection` (deletes the user row, its blocks, and adds the id to `DeletedAccounts` after the commit).
- Produces: `DeleteAccount(Guid Caller) : IRequest<Result>, IRequiresDataUnitOfWork`; `DELETE /me` → 204.

- [ ] **Step 1: Write the failing deletion tests**

`Samples/Social.Api.Tests/DeletionTests.cs`:

```csharp
using System.Net;

using Social.Contracts;

namespace Social.Api.Tests;

[Collection("api")]
public sealed class DeletionTests(ApiFixture api)
{
	private readonly ApiClient _client = new(api.CreateClient());

	[Fact]
	public async Task Delete_NotifiesFriends_RemovesEverything_AndRefusesTheToken()
	{
		(AccountDto gone, string goneToken) = await _client.SignUpAsync();
		(AccountDto friend, string friendToken) = await _client.SignUpAsync();
		(AccountDto pending, string pendingToken) = await _client.SignUpAsync();
		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Post, $"/users/{friend.Id}/friend-request", goneToken));
		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Post, $"/users/{gone.Id}/friend-request/accept", friendToken));
		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Post, $"/users/{gone.Id}/friend-request", pendingToken));
		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Put, $"/users/{pending.Id}/block", goneToken));

		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Delete, "/me", goneToken));

		IReadOnlyList<NotificationDto> forFriend = await Notifications.WaitForAsync(_client, friendToken,
			n => n.Any(x => x.Kind == NotificationKinds.FriendAccountDeleted));
		Assert.Contains(forFriend, x => x.Kind == NotificationKinds.FriendAccountDeleted && x.OtherUserId == gone.Id && x.OtherUserName == gone.Name);
		Assert.Equal(HttpStatusCode.Unauthorized, await _client.SendAsync(HttpMethod.Get, "/me", goneToken));
		Assert.Equal(HttpStatusCode.NotFound, await _client.SendAsync(HttpMethod.Get, $"/users/{gone.Id}", friendToken));
		Assert.Equal(HttpStatusCode.NotFound, await _client.SendAsync(HttpMethod.Post, $"/users/{gone.Id}/friend-request", pendingToken));
		Assert.Equal(HttpStatusCode.OK, await _client.SendAsync(HttpMethod.Get, "/me", friendToken));
	}

	[Fact]
	public async Task Delete_Twice_SecondIs401()
	{
		(_, string token) = await _client.SignUpAsync();

		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Delete, "/me", token));
		Assert.Equal(HttpStatusCode.Unauthorized, await _client.SendAsync(HttpMethod.Delete, "/me", token));
	}
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `bash Samples/build/test.sh "FullyQualifiedName~DeletionTests"`
Expected: `Expected: NoContent, Actual: MethodNotAllowed` on `DELETE /me`.

- [ ] **Step 3: Write the deletion**

`Samples/Social.Api/Features/Accounts/DeleteAccount.cs`:

```csharp
using System.Data;
using System.Data.Common;
using System.Events.Domain;
using System.Events.DomainEvents;
using System.Handlers;
using System.Results;

using Social.Api.Domain;
using Social.Api.Features.Friendships;
using Social.Api.Persistence;

namespace Social.Api.Features.Accounts;

public sealed record DeleteAccount(Guid Caller) : IRequest<Result>, IRequiresDataUnitOfWork;

/// <summary>Dissolves every pair of the account (each friend is notified), then deletes the account, in one
/// transaction.</summary>
public sealed class DeleteAccountHandler(
	IAggregateStore<UserAccount> accounts,
	IAggregateStore<Friendship> pairs,
	IDataRepository<FriendshipRow> friendships) : IRequestHandler<DeleteAccount, Result>
{
	private const string Partners = """
		SELECT CASE WHEN "UserLow" = @me THEN "UserHigh" ELSE "UserLow" END FROM "Social"."Friendships" WHERE "UserLow" = @me OR "UserHigh" = @me
		UNION
		SELECT CASE WHEN "BlockerId" = @me THEN "BlockedId" ELSE "BlockerId" END FROM "Social"."Blocks" WHERE "BlockerId" = @me OR "BlockedId" = @me
		""";

	public async ValueTask<Result> HandleAsync(DeleteAccount request, CancellationToken cancellationToken = default)
	{
		Guid me = request.Caller;
		List<Guid> partners = await friendships.QueryRawAsync(Partners, static (DbDataReader row) => row.GetGuid(0),
			[new SqlParameter { Name = "me", Value = me }], cancellationToken).ToListAsync(cancellationToken).ConfigureAwait(false);

		try
		{
			foreach (Guid partner in partners)
			{
				Friendship pair = await pairs.ReadAsync(PairId.For(me, partner), cancellationToken).ConfigureAwait(false);
				if (pair.Dissolve(me))
				{
					_ = await pairs.AppendAsync(pair, cancellationToken).ConfigureAwait(false);
				}
			}

			UserAccount account = await accounts.ReadAsync(me, cancellationToken).ConfigureAwait(false);
			if (!account.Delete())
			{
				return Result.Unauthorized();
			}

			_ = await accounts.AppendAsync(account, cancellationToken).ConfigureAwait(false);
		}
		catch (EventStreamConcurrencyException)
		{
			return FriendshipResults.Concurrency();
		}

		return Result.NoContent();
	}
}
```

In `AccountRoutes.AddRoutes`, after the `me.MapGet(...)`:

```csharp
		me.MapDelete("/", (ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
			mediator.SendAsync<DeleteAccount, Result>(new DeleteAccount(user.CallerId()), cancellationToken));
```

- [ ] **Step 4: Run all the API tests**

Run: `bash Samples/build/test.sh "FullyQualifiedName~Social.Api.Tests"`
Expected: `Passed! - Failed: 0`.

- [ ] **Step 5: Commit**

```bash
git add Samples
git commit -m "Samples: account deletion — every pair dissolved (friends notified), the account gone and its tokens refused

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 9: Native AOT publication and the containers

**Files:**
- Create: `Samples/build/aot.sh`, `Samples/Social.Api/Dockerfile`, `Samples/Social.LoadTest/Dockerfile`, `Samples/docker-compose.yml`, `Samples/.dockerignore`

**Interfaces:**
- Produces: `bash Samples/build/aot.sh` exits 0 only on a clean Native AOT publish; `docker compose -f Samples/docker-compose.yml up db api` serves the API on `http://localhost:8080`; the `loadtest` service runs `Social.LoadTest` against `http://api:8080/` with `/reports` mounted on `Samples/reports`.

- [ ] **Step 1: Write the AOT gate**

`Samples/build/aot.sh`:

```bash
#!/usr/bin/env bash
# Publishes Social.Api Native AOT (linux-x64) from the local packages and fails on any trim (IL2xxx), AOT (IL3xxx) or
# generator (X??nnn) warning.
set -uo pipefail
MSYS_NO_PATHCONV=1 docker run --rm \
  -v "C:/Users/Kamersoft/Software:/work" -v xnet-art-samples-aot:/artifacts -w /work/Xpandables.Net/Samples \
  mcr.microsoft.com/dotnet/sdk:10.0 bash -c "
apt-get update -qq >/dev/null && apt-get install -y -qq clang zlib1g-dev >/dev/null 2>&1 || exit 2
dotnet publish Social.Api/Social.Api.csproj -r linux-x64 -c Release -p:TreatWarningsAsErrors=false --artifacts-path /artifacts > .aot.log 2>&1; rc=\$?
grep -E 'warning (IL[23][0-9]{3}|X[A-Z]{2}[0-9]{3}|RDG[0-9]{3})' .aot.log | sort -u > .aot-warnings.log
cat .aot-warnings.log; ls -la /artifacts/publish/Social.Api/release_linux-x64/Social.Api
[ \$rc -eq 0 ] && [ ! -s .aot-warnings.log ]"
```

Append `Samples/.aot.log` and `Samples/.aot-warnings.log` to the root `.gitignore`.

- [ ] **Step 2: Run the gate**

Run: `bash Samples/build/aot.sh; echo exit=$?`
Expected: no warning lines, the binary listed, `exit=0`. A warning names its type and member: fix the cause in the sample (a missing `[JsonSerializable]`, a lambda passed through a variable, an anonymous projection) and run the gate again. `NpgsqlSlimDataSourceBuilder` is the trimming-friendly builder; when a type mapping it lacks is needed at run time (the API tests in Task 10 run the published binary), enable that mapping on the slim builder.

- [ ] **Step 3: Write the images and the compose file**

`Samples/.dockerignore`:

```
**/bin
**/obj
.packages
reports
*.log
```

`Samples/Social.Api/Dockerfile` (build context `Samples/`, extra context `nugets`):

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
RUN apt-get update -qq && apt-get install -y -qq clang zlib1g-dev >/dev/null
WORKDIR /src
COPY --from=nugets . /nugets
COPY . .
RUN cp nuget.docker.config nuget.config \
 && dotnet publish Social.Api/Social.Api.csproj -r linux-x64 -c Release -p:TreatWarningsAsErrors=false -o /app

FROM mcr.microsoft.com/dotnet/runtime-deps:10.0
WORKDIR /app
COPY --from=build /app/Social.Api .
COPY --from=build /app/appsettings.json .
ENV ASPNETCORE_URLS=http://0.0.0.0:8080
EXPOSE 8080
ENTRYPOINT ["./Social.Api"]
```

`Samples/Social.LoadTest/Dockerfile`:

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY --from=nugets . /nugets
COPY . .
RUN cp nuget.docker.config nuget.config \
 && dotnet publish Social.LoadTest/Social.LoadTest.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "Social.LoadTest.dll"]
```

`global.json` sits above the build context; inside the image the SDK in use is the image's (10.0.401).

`Samples/docker-compose.yml`:

```yaml
name: social

services:
  db:
    image: postgres:17-alpine
    environment:
      POSTGRES_USER: social
      POSTGRES_PASSWORD: social
      POSTGRES_DB: social
    command: ["postgres", "-c", "max_connections=400", "-c", "shared_buffers=512MB"]
    healthcheck:
      test: ["CMD-SHELL", "pg_isready -U social -d social"]
      interval: 2s
      timeout: 3s
      retries: 30

  api:
    build:
      context: .
      dockerfile: Social.Api/Dockerfile
      additional_contexts:
        nugets: ../../Nugets
    environment:
      ConnectionStrings__Social: "Host=db;Database=social;Username=social;Password=social;Maximum Pool Size=300"
      Security__JwtKey: "load-test-signing-key-of-at-least-32-bytes"
      Security__PasswordIterations: "${PASSWORD_ITERATIONS:-600000}"
    ports:
      - "8080:8080"
    depends_on:
      db:
        condition: service_healthy

  loadtest:
    build:
      context: .
      dockerfile: Social.LoadTest/Dockerfile
      additional_contexts:
        nugets: ../../Nugets
    environment:
      API_URL: "http://api:8080/"
      DB_CONNECTION: "Host=db;Database=social;Username=social;Password=social"
      STEPS: "${STEPS:-100,1000,5000,10000}"
      REPORTS: "/reports"
    volumes:
      - ./reports:/reports
    depends_on:
      - api
    profiles: ["load"]
```

- [ ] **Step 4: Start the API in compose and check its health**

Run:

```bash
cd Samples && docker compose up -d --build db api && sleep 15 && curl -s -o /dev/null -w "%{http_code}\n" http://localhost:8080/health; docker compose logs api | tail -5; docker compose down
```

Expected: `200`, and the API log shows `Now listening on: http://0.0.0.0:8080`.

- [ ] **Step 5: Commit**

```bash
git add Samples .gitignore
git commit -m "Samples: Native AOT publication gate and the db, api and load test containers

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 10: The load client

**Files:**
- Create: `Samples/Social.LoadTest/LoadJsonContext.cs`, `Requests.cs`, `Metrics.cs`, `SocialClient.cs`, `Ledger.cs`, `Journey.cs`, `Verifier.cs`, `Report.cs`, `Database.cs`, `LoadOptions.cs`
- Modify: `Samples/Social.LoadTest/Program.cs`
- Create: `Samples/build/run.sh`
- Test: `Samples/Social.LoadTest.Tests/MetricsTests.cs`, `Samples/Social.LoadTest.Tests/LedgerTests.cs`

**Interfaces:**
- Consumes: the contracts (Task 2), the routes (Tasks 5–8), `Samples/docs/api-rests.md`.
- Produces:
  - `sealed class Metrics { void Record(string endpoint, int status, TimeSpan elapsed); IReadOnlyList<EndpointStats> Snapshot(); long Requests; void Retried(); long Retries; void Unexpected(string reason); IReadOnlyList<string> Failures; }`, `sealed record EndpointStats(string Endpoint, long Count, double P50, double P95, double P99, IReadOnlyDictionary<int, long> Statuses)`; `static double Percentile(double[] sorted, double q)`
  - `sealed class Ledger { Record(...) }` with expected notifications: `IEnumerable<(Guid Recipient, string Kind, Guid Other)> ExpectedNotifications()`
  - `sealed class SocialClient` (one per virtual user, wraps `IRestClient`, records metrics, retries retryable 409s ≤ 5 times)
  - `sealed class Journey { Task<StepResult> RunAsync(int users, CancellationToken ct); }`
  - `sealed class Verifier { Task<IReadOnlyList<string>> VerifyAsync(...); }`
  - `static class Report { string Markdown(IReadOnlyList<StepResult> steps); }`
  - `sealed record StepResult(int Users, TimeSpan Elapsed, IReadOnlyList<EndpointStats> Endpoints, long Requests, long Retries, IReadOnlyList<string> Failures, IReadOnlyList<string> Violations, double DeliveryP50, double DeliveryP95)`

- [ ] **Step 1: Write the failing metrics and ledger tests**

`Samples/Social.LoadTest.Tests/MetricsTests.cs`:

```csharp
using Social.LoadTest;

namespace Social.LoadTest.Tests;

public sealed class MetricsTests
{
	[Fact]
	public void Percentiles_AreNearestRank()
	{
		double[] sorted = [.. Enumerable.Range(1, 100).Select(i => (double)i)];

		Assert.Equal(50, Metrics.Percentile(sorted, 0.50));
		Assert.Equal(95, Metrics.Percentile(sorted, 0.95));
		Assert.Equal(99, Metrics.Percentile(sorted, 0.99));
		Assert.Equal(1, Metrics.Percentile([1d], 0.99));
	}

	[Fact]
	public void Record_GroupsByEndpoint_AndCountsStatuses()
	{
		var metrics = new Metrics();
		metrics.Record("GET /users", 200, TimeSpan.FromMilliseconds(10));
		metrics.Record("GET /users", 200, TimeSpan.FromMilliseconds(30));
		metrics.Record("GET /users", 409, TimeSpan.FromMilliseconds(20));

		EndpointStats stats = Assert.Single(metrics.Snapshot());
		Assert.Equal(3, stats.Count);
		Assert.Equal(2, stats.Statuses[200]);
		Assert.Equal(20, stats.P50);
		Assert.Equal(3, metrics.Requests);
	}
}
```

`Samples/Social.LoadTest.Tests/LedgerTests.cs`:

```csharp
using Social.Contracts;
using Social.LoadTest;

namespace Social.LoadTest.Tests;

public sealed class LedgerTests
{
	[Fact]
	public void EndedFriendship_ExpectsBoth_DeletedAccount_ExpectsItsFriends_SkipsTheDeleted()
	{
		Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid(), d = Guid.NewGuid();
		var ledger = new Ledger();
		ledger.Ended(a, b);
		ledger.Deleted(c, friends: [a, d]);
		ledger.Deleted(d, friends: []);

		(Guid, string, Guid)[] expected = [.. ledger.ExpectedNotifications()];

		Assert.Contains((a, NotificationKinds.FriendshipEnded, b), expected);
		Assert.Contains((b, NotificationKinds.FriendshipEnded, a), expected);
		Assert.Contains((a, NotificationKinds.FriendAccountDeleted, c), expected);
		Assert.DoesNotContain(expected, e => e.Item1 == d);
	}
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `bash Samples/build/test.sh "FullyQualifiedName~Social.LoadTest.Tests"`
Expected: build errors `CS0246: The type or namespace name 'Metrics' could not be found`.

- [ ] **Step 3: Write the metrics and the ledger**

`Samples/Social.LoadTest/Metrics.cs`:

```csharp
using System.Collections.Concurrent;

namespace Social.LoadTest;

public sealed record EndpointStats(string Endpoint, long Count, double P50, double P95, double P99, IReadOnlyDictionary<int, long> Statuses);

/// <summary>Latencies and statuses per endpoint, retries, and unexpected outcomes of one step.</summary>
public sealed class Metrics
{
	private readonly ConcurrentDictionary<string, Recorder> _endpoints = new();
	private readonly ConcurrentQueue<string> _failures = new();
	private long _requests;
	private long _retries;

	public long Requests => Interlocked.Read(ref _requests);
	public long Retries => Interlocked.Read(ref _retries);
	public IReadOnlyList<string> Failures => [.. _failures];

	public void Record(string endpoint, int status, TimeSpan elapsed)
	{
		_ = Interlocked.Increment(ref _requests);
		_endpoints.GetOrAdd(endpoint, static _ => new Recorder()).Add(status, elapsed.TotalMilliseconds);
	}

	public void Retried() => Interlocked.Increment(ref _retries);

	public void Unexpected(string reason)
	{
		if (_failures.Count < 200)
		{
			_failures.Enqueue(reason);
		}
	}

	public IReadOnlyList<EndpointStats> Snapshot() =>
		[.. _endpoints.OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => entry.Value.Stats(entry.Key))];

	/// <summary>Nearest-rank percentile of an ascending array.</summary>
	public static double Percentile(double[] sorted, double q) =>
		sorted.Length == 0 ? 0 : sorted[Math.Clamp((int)Math.Ceiling(q * sorted.Length) - 1, 0, sorted.Length - 1)];

	private sealed class Recorder
	{
		private readonly Lock _lock = new();
		private readonly List<double> _latencies = [];
		private readonly Dictionary<int, long> _statuses = [];

		public void Add(int status, double milliseconds)
		{
			lock (_lock)
			{
				_latencies.Add(milliseconds);
				_statuses[status] = _statuses.GetValueOrDefault(status) + 1;
			}
		}

		public EndpointStats Stats(string endpoint)
		{
			lock (_lock)
			{
				double[] sorted = [.. _latencies];
				Array.Sort(sorted);
				return new EndpointStats(endpoint, sorted.Length, Percentile(sorted, 0.50), Percentile(sorted, 0.95), Percentile(sorted, 0.99), new Dictionary<int, long>(_statuses));
			}
		}
	}
}
```

`Samples/Social.LoadTest/Ledger.cs`:

```csharp
using System.Collections.Concurrent;

using Social.Contracts;

namespace Social.LoadTest;

/// <summary>What the client saw succeed, and the notifications it implies.</summary>
public sealed class Ledger
{
	private readonly ConcurrentBag<(Guid A, Guid B)> _ended = [];
	private readonly ConcurrentDictionary<Guid, Guid[]> _deleted = new();
	private readonly ConcurrentBag<(Guid Blocker, Guid Blocked)> _blocks = [];

	public IReadOnlyCollection<Guid> DeletedUsers => [.. _deleted.Keys];
	public IReadOnlyCollection<(Guid Blocker, Guid Blocked)> Blocks => [.. _blocks];

	public void Ended(Guid a, Guid b) => _ended.Add((a, b));

	public void Blocked(Guid blocker, Guid blocked, bool endedFriendship)
	{
		_blocks.Add((blocker, blocked));
		if (endedFriendship)
		{
			Ended(blocker, blocked);
		}
	}

	public void Deleted(Guid user, IReadOnlyCollection<Guid> friends) => _deleted[user] = [.. friends];

	/// <summary>How many times the client ended the friendship between the two users (either way).</summary>
	public int EndCount(Guid a, Guid b) => _ended.Count(pair => (pair.A == a && pair.B == b) || (pair.A == b && pair.B == a));

	/// <summary>Every notification a living user must have: both parties of an ended friendship, every friend of a
	/// deleted account. A deleted user's own notifications cannot be read, so they are not expected.</summary>
	public IEnumerable<(Guid Recipient, string Kind, Guid Other)> ExpectedNotifications() =>
		AllNotifications().Where(expected => !_deleted.ContainsKey(expected.Recipient));

	private IEnumerable<(Guid Recipient, string Kind, Guid Other)> AllNotifications()
	{
		foreach ((Guid a, Guid b) in _ended)
		{
			yield return (a, NotificationKinds.FriendshipEnded, b);
			yield return (b, NotificationKinds.FriendshipEnded, a);
		}

		foreach ((Guid user, Guid[] friends) in _deleted)
		{
			foreach (Guid friend in friends)
			{
				yield return (friend, NotificationKinds.FriendAccountDeleted, user);
			}
		}
	}
}
```

- [ ] **Step 4: Run the client tests**

Run: `bash Samples/build/test.sh "FullyQualifiedName~Social.LoadTest.Tests"`
Expected: `Passed! - Failed: 0, Passed: 3`

- [ ] **Step 5: Write the REST requests and the client**

`Samples/Social.LoadTest/LoadJsonContext.cs`:

```csharp
using System.Text.Json;
using System.Text.Json.Serialization;

using Social.Contracts;

namespace Social.LoadTest;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(RegisterAccountBody))]
[JsonSerializable(typeof(AccountDto))]
[JsonSerializable(typeof(TokenBody))]
[JsonSerializable(typeof(TokenDto))]
[JsonSerializable(typeof(UserDto))]
[JsonSerializable(typeof(FriendDto))]
[JsonSerializable(typeof(FriendRequestDto))]
[JsonSerializable(typeof(NotificationDto))]
internal sealed partial class LoadJsonContext : JsonSerializerContext;
```

`Samples/Social.LoadTest/Requests.cs`:

```csharp
using System.Globalization;
using System.Net.Http.Headers;
using System.Rests;

using Social.Contracts;

using static System.Rests.RestSettings;

namespace Social.LoadTest;

[RestPost("/accounts", IsSecured = false)]
internal sealed partial record RegisterRequest(RegisterAccountBody Body) : IRestRequestResult<AccountDto>, IRestString
{
	public object GetStringContent() => Body;
}

[RestPost("/auth/token", IsSecured = false)]
internal sealed partial record TokenRequest(TokenBody Body) : IRestRequestResult<TokenDto>, IRestString
{
	public object GetStringContent() => Body;
}

/// <summary>A bearer request on <c>/users/{id}...</c>.</summary>
internal abstract partial record UserAction(Guid Id, string Token) : IRestPathString, IRestBasicAuthentication
{
	public IDictionary<string, string> GetPathString() => new Dictionary<string, string> { ["id"] = Id.ToString() };
	public AuthenticationHeaderValue GetAuthenticationHeaderValue() => new("Bearer", Token);
}

[RestPost("/users/{id}/friend-request", Location = Location.Path | Location.BasicAuth)]
internal sealed partial record SendFriendRequest(Guid Id, string Token) : UserAction(Id, Token), IRestRequest;

[RestPost("/users/{id}/friend-request/accept", Location = Location.Path | Location.BasicAuth)]
internal sealed partial record AcceptFriendRequest(Guid Id, string Token) : UserAction(Id, Token), IRestRequest;

[RestPost("/users/{id}/friend-request/decline", Location = Location.Path | Location.BasicAuth)]
internal sealed partial record DeclineFriendRequest(Guid Id, string Token) : UserAction(Id, Token), IRestRequest;

[RestDelete("/users/{id}/friendship", Location = Location.Path | Location.BasicAuth)]
internal sealed partial record EndFriendship(Guid Id, string Token) : UserAction(Id, Token), IRestRequest;

[RestPut("/users/{id}/block", Location = Location.Path | Location.BasicAuth)]
internal sealed partial record BlockUser(Guid Id, string Token) : UserAction(Id, Token), IRestRequest;

[RestGet("/users/{id}", Location = Location.Path | Location.BasicAuth)]
internal sealed partial record GetUserRequest(Guid Id, string Token) : UserAction(Id, Token), IRestRequestResult<UserDto>;

[RestGet("/me", Location = Location.BasicAuth)]
internal sealed partial record GetMeRequest(string Token) : IRestRequestResult<AccountDto>, IRestBasicAuthentication
{
	public AuthenticationHeaderValue GetAuthenticationHeaderValue() => new("Bearer", Token);
}

[RestDelete("/me", Location = Location.BasicAuth)]
internal sealed partial record DeleteMeRequest(string Token) : IRestRequest, IRestBasicAuthentication
{
	public AuthenticationHeaderValue GetAuthenticationHeaderValue() => new("Bearer", Token);
}

/// <summary>A bearer, keyset-paged list.</summary>
internal abstract partial record PageRequest(string Token, int PageSize, string? After, string? Direction = null)
	: IRestQueryString, IRestBasicAuthentication
{
	public IDictionary<string, string?>? GetQueryString() => new Dictionary<string, string?>
	{
		["pageSize"] = PageSize.ToString(CultureInfo.InvariantCulture),
		["after"] = After,
		["direction"] = Direction,
	};

	public AuthenticationHeaderValue GetAuthenticationHeaderValue() => new("Bearer", Token);
}

[RestGet("/users", Location = Location.Query | Location.BasicAuth)]
internal sealed partial record ListUsersRequest(string Token, int PageSize, string? After)
	: PageRequest(Token, PageSize, After), IRestRequestStreamPaged<UserDto>;

[RestGet("/me/friends", Location = Location.Query | Location.BasicAuth)]
internal sealed partial record ListFriendsRequest(string Token, int PageSize, string? After)
	: PageRequest(Token, PageSize, After), IRestRequestStreamPaged<FriendDto>;

[RestGet("/me/friend-requests", Location = Location.Query | Location.BasicAuth)]
internal sealed partial record ListFriendRequestsRequest(string Token, string Direction, int PageSize, string? After)
	: PageRequest(Token, PageSize, After, Direction), IRestRequestStreamPaged<FriendRequestDto>;

[RestGet("/me/notifications", Location = Location.Query | Location.BasicAuth)]
internal sealed partial record ListNotificationsRequest(string Token, int PageSize, string? After)
	: PageRequest(Token, PageSize, After), IRestRequestStreamPaged<NotificationDto>;
```

`Samples/Social.LoadTest/SocialClient.cs`:

```csharp
using System.Diagnostics;
using System.Net;
using System.Rests;
using System.Results;

using Social.Contracts;

namespace Social.LoadTest;

/// <summary>The API as one virtual user calls it: every call timed and recorded, a retryable 409 sent again (5 times
/// at most), anything 5xx or impossible reported as unexpected.</summary>
internal sealed class SocialClient(IRestClient rest, Metrics metrics)
{
	public void Unexpected(string reason) => metrics.Unexpected(reason);

	public async Task<(HttpStatusCode Status, Result Result)> SendAsync<TRequest>(string endpoint, Func<TRequest> request, CancellationToken cancellationToken)
		where TRequest : IRestRequest
	{
		for (int attempt = 0; ; attempt++)
		{
			long start = Stopwatch.GetTimestamp();
			using RestResponse response = await rest.SendAsync(request(), cancellationToken).ConfigureAwait(false);
			HttpStatusCode status = response.Result.StatusCode;
			metrics.Record(endpoint, (int)status, Stopwatch.GetElapsedTime(start));
			if (status == HttpStatusCode.Conflict && response.Result.Extensions.TryGetStringEntry("retryable") == "true" && attempt < 5)
			{
				metrics.Retried();
				continue;
			}

			if ((int)status >= 500)
			{
				metrics.Unexpected($"{endpoint}: {(int)status} {response.Result.Title} {response.Result.Detail}");
			}

			return (status, response.Result);
		}
	}

	public async Task<List<T>> AllPagesAsync<T>(string endpoint, Func<string?, IRestRequestStreamPaged<T>> page, int maxPages, CancellationToken cancellationToken)
		where T : notnull
	{
		List<T> all = [];
		string? after = null;
		for (int index = 0; index < maxPages; index++)
		{
			long start = Stopwatch.GetTimestamp();
			using RestResponse response = await rest.SendAsync(page(after), cancellationToken).ConfigureAwait(false);
			if (response.Result.GetObjectValue() is not IAsyncPagedEnumerable<T?> items)
			{
				metrics.Record(endpoint, (int)response.Result.StatusCode, Stopwatch.GetElapsedTime(start));
				metrics.Unexpected($"{endpoint}: {(int)response.Result.StatusCode} {response.Result.Title}");
				return all;
			}

			await foreach (T? item in items.WithCancellation(cancellationToken).ConfigureAwait(false))
			{
				all.Add(item!);
			}

			Pagination pagination = await items.GetPaginationAsync(cancellationToken).ConfigureAwait(false);
			metrics.Record(endpoint, (int)response.Result.StatusCode, Stopwatch.GetElapsedTime(start));
			after = pagination.ContinuationToken;
			if (after is null)
			{
				break;
			}
		}

		return all;
	}
}
```

- [ ] **Step 6: Write the journey, the verifier, the report and the database reset**

`Samples/Social.LoadTest/LoadOptions.cs`:

```csharp
namespace Social.LoadTest;

internal sealed record LoadOptions(Uri Api, string Database, int[] Steps, string Reports, int Seed)
{
	public static LoadOptions FromEnvironment() => new(
		new Uri(Environment.GetEnvironmentVariable("API_URL") ?? "http://localhost:8080/"),
		Environment.GetEnvironmentVariable("DB_CONNECTION") ?? "Host=localhost;Database=social;Username=social;Password=social",
		[.. (Environment.GetEnvironmentVariable("STEPS") ?? "100,1000,5000,10000").Split(',').Select(int.Parse)],
		Environment.GetEnvironmentVariable("REPORTS") ?? "reports",
		int.Parse(Environment.GetEnvironmentVariable("SEED") ?? "42", System.Globalization.CultureInfo.InvariantCulture));
}
```

`Samples/Social.LoadTest/Database.cs`:

```csharp
using Npgsql;

namespace Social.LoadTest;

/// <summary>Empties the API's tables before a step, so each step starts from the same state.</summary>
internal static class Database
{
	public static async Task ResetAsync(string connectionString, CancellationToken cancellationToken)
	{
		await using NpgsqlDataSource dataSource = NpgsqlDataSource.Create(connectionString);
		await using NpgsqlCommand command = dataSource.CreateCommand("""
			TRUNCATE "Social"."Users", "Social"."Friendships", "Social"."Blocks", "Social"."Notifications",
				"Event"."EventDomain", "Event"."EventOutbox", "Event"."EventInbox", "Event"."EventSnapshot"
			""");
		_ = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
	}
}
```

`Samples/Social.LoadTest/Journey.cs`:

```csharp
using System.Diagnostics;
using System.Net;
using System.Rests;

using Social.Contracts;

namespace Social.LoadTest;

public sealed record StepResult(
	int Users, TimeSpan Elapsed, IReadOnlyList<EndpointStats> Endpoints, long Requests, long Retries,
	IReadOnlyList<string> Failures, IReadOnlyList<string> Violations, double DeliveryP50, double DeliveryP95);

internal sealed record VirtualUser(int Index, Guid Id, string Name, string Token);

/// <summary>One step: every virtual user registers and signs in, requests about five users, answers its requests
/// (80 % accepted), browses, then some end a friendship (10 %), block someone (5 %) and delete their account (2 %).
/// Each phase runs all users at once; the next phase starts when the previous one is done.</summary>
internal sealed class Journey(IRestClient rest, int seed)
{
	public async Task<(Metrics Metrics, Ledger Ledger, VirtualUser[] Users, TimeSpan Elapsed)> RunAsync(int count, CancellationToken cancellationToken)
	{
		var metrics = new Metrics();
		var client = new SocialClient(rest, metrics);
		var ledger = new Ledger();
		long start = Stopwatch.GetTimestamp();
		string run = Guid.NewGuid().ToString("N")[..8];

		VirtualUser?[] registered = await Task.WhenAll(Enumerable.Range(0, count).Select(i => RegisterAsync(client, run, i, cancellationToken)));
		VirtualUser[] users = [.. registered.OfType<VirtualUser>()];

		await Task.WhenAll(users.Select(user => RequestAsync(client, user, users, cancellationToken)));
		await Task.WhenAll(users.Select(user => AnswerAsync(client, user, cancellationToken)));
		await Task.WhenAll(users.Select(user => BrowseAsync(client, user, cancellationToken)));
		await Task.WhenAll(users.Select(user => ChangeAsync(client, ledger, user, users, cancellationToken)));
		await Task.WhenAll(users.Where(user => Chance(user, 3, 0.02)).Select(user => DeleteAsync(client, ledger, user, cancellationToken)));

		return (metrics, ledger, users, Stopwatch.GetElapsedTime(start));
	}

	private Random RandomOf(VirtualUser user, int phase) => new(HashCode.Combine(seed, user.Index, phase));

	private bool Chance(VirtualUser user, int phase, double probability) => RandomOf(user, phase).NextDouble() < probability;

	private static async Task<VirtualUser?> RegisterAsync(SocialClient client, string run, int index, CancellationToken cancellationToken)
	{
		var body = new RegisterAccountBody($"user-{index}", $"u{index}-{run}@load.test", new DateOnly(1990, 1, 1).AddDays(index % 3000), "load-test-password");
		(HttpStatusCode created, System.Results.Result account) = await client.SendAsync("POST /accounts", () => new RegisterRequest(body), cancellationToken);
		(HttpStatusCode signedIn, System.Results.Result token) = await client.SendAsync("POST /auth/token", () => new TokenRequest(new TokenBody(body.Email, body.Password)), cancellationToken);
		return created == HttpStatusCode.Created && signedIn == HttpStatusCode.OK
			&& account.GetObjectValue() is AccountDto dto && token.GetObjectValue() is TokenDto issued
			? new VirtualUser(index, dto.Id, dto.Name, issued.AccessToken)
			: null;
	}

	private async Task RequestAsync(SocialClient client, VirtualUser user, VirtualUser[] users, CancellationToken cancellationToken)
	{
		Random random = RandomOf(user, 1);
		foreach (VirtualUser target in Enumerable.Range(0, 5).Select(_ => users[random.Next(users.Length)]).Where(target => target.Id != user.Id).Distinct())
		{
			(HttpStatusCode status, _) = await client.SendAsync("POST /users/{id}/friend-request", () => new SendFriendRequest(target.Id, user.Token), cancellationToken);
			if (status is not (HttpStatusCode.NoContent or HttpStatusCode.Conflict))
			{
				client.Unexpected($"request {user.Index}->{target.Index}: {(int)status}");
			}
		}
	}

	private async Task AnswerAsync(SocialClient client, VirtualUser user, CancellationToken cancellationToken)
	{
		Random random = RandomOf(user, 2);
		List<FriendRequestDto> incoming = await client.AllPagesAsync("GET /me/friend-requests",
			after => new ListFriendRequestsRequest(user.Token, FriendRequestDirections.Incoming, 100, after), 10, cancellationToken);
		foreach (FriendRequestDto request in incoming)
		{
			(HttpStatusCode status, _) = random.NextDouble() < 0.8
				? await client.SendAsync("POST /users/{id}/friend-request/accept", () => new AcceptFriendRequest(request.UserId, user.Token), cancellationToken)
				: await client.SendAsync("POST /users/{id}/friend-request/decline", () => new DeclineFriendRequest(request.UserId, user.Token), cancellationToken);
			if (status is not (HttpStatusCode.NoContent or HttpStatusCode.Conflict))
			{
				client.Unexpected($"answer {user.Index}<-{request.UserId}: {(int)status}");
			}
		}
	}

	private static async Task BrowseAsync(SocialClient client, VirtualUser user, CancellationToken cancellationToken)
	{
		_ = await client.AllPagesAsync("GET /users", after => new ListUsersRequest(user.Token, 50, after), 2, cancellationToken);
		_ = await client.AllPagesAsync("GET /me/notifications", after => new ListNotificationsRequest(user.Token, 50, after), 1, cancellationToken);
	}

	private async Task ChangeAsync(SocialClient client, Ledger ledger, VirtualUser user, VirtualUser[] users, CancellationToken cancellationToken)
	{
		Random random = RandomOf(user, 4);
		double roll = random.NextDouble();
		if (roll < 0.10)
		{
			List<FriendDto> friends = await client.AllPagesAsync("GET /me/friends", after => new ListFriendsRequest(user.Token, 100, after), 1, cancellationToken);
			if (friends.Count > 0)
			{
				FriendDto friend = friends[random.Next(friends.Count)];
				(HttpStatusCode status, _) = await client.SendAsync("DELETE /users/{id}/friendship", () => new EndFriendship(friend.Id, user.Token), cancellationToken);
				if (status == HttpStatusCode.NoContent)
				{
					ledger.Ended(user.Id, friend.Id);
				}
			}
		}
		else if (roll < 0.15)
		{
			VirtualUser target = users[random.Next(users.Length)];
			if (target.Id != user.Id)
			{
				List<FriendDto> friends = await client.AllPagesAsync("GET /me/friends", after => new ListFriendsRequest(user.Token, 100, after), 10, cancellationToken);
				bool wereFriends = friends.Any(friend => friend.Id == target.Id);
				(HttpStatusCode status, _) = await client.SendAsync("PUT /users/{id}/block", () => new BlockUser(target.Id, user.Token), cancellationToken);
				if (status == HttpStatusCode.NoContent)
				{
					ledger.Blocked(user.Id, target.Id, wereFriends);
				}
			}
		}
	}

	private static async Task DeleteAsync(SocialClient client, Ledger ledger, VirtualUser user, CancellationToken cancellationToken)
	{
		List<FriendDto> friends = await client.AllPagesAsync("GET /me/friends", after => new ListFriendsRequest(user.Token, 100, after), 10, cancellationToken);
		(HttpStatusCode status, _) = await client.SendAsync("DELETE /me", () => new DeleteMeRequest(user.Token), cancellationToken);
		if (status == HttpStatusCode.NoContent)
		{
			ledger.Deleted(user.Id, [.. friends.Select(friend => friend.Id)]);
		}
		else
		{
			client.Unexpected($"delete {user.Index}: {(int)status}");
		}
	}
}
```

`Samples/Social.LoadTest/Verifier.cs`:

```csharp
using System.Net;

using Social.Contracts;

namespace Social.LoadTest;

/// <summary>The invariants after a step, once the outbox is delivered.</summary>
internal sealed class Verifier(SocialClient client)
{
	public async Task<(List<string> Violations, double DeliveryP50, double DeliveryP95)> VerifyAsync(
		VirtualUser[] users, Ledger ledger, CancellationToken cancellationToken)
	{
		var violations = new List<string>();
		HashSet<Guid> deleted = [.. ledger.DeletedUsers];
		VirtualUser[] living = [.. users.Where(user => !deleted.Contains(user.Id))];
		Dictionary<Guid, VirtualUser> byId = users.ToDictionary(user => user.Id);

		// Notifications: poll until every expected one is there, 60 seconds at most; record how late each arrived.
		var expected = ledger.ExpectedNotifications().GroupBy(e => e.Recipient).ToDictionary(g => g.Key, g => g.Select(e => (e.Kind, e.Other)).ToList());
		var delays = new List<double>();
		DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(60);
		var missing = new Dictionary<Guid, List<(string Kind, Guid Other)>>(expected);
		while (missing.Count > 0 && DateTimeOffset.UtcNow < deadline)
		{
			foreach ((Guid recipient, List<(string Kind, Guid Other)> wanted) in missing.ToArray())
			{
				List<NotificationDto> notes = await client.AllPagesAsync("GET /me/notifications",
					after => new ListNotificationsRequest(byId[recipient].Token, 100, after), 20, cancellationToken);
				if (wanted.All(w => notes.Any(n => n.Kind == w.Kind && n.OtherUserId == w.Other)))
				{
					delays.AddRange(notes.Select(n => (DateTimeOffset.UtcNow - n.OccurredOn).TotalMilliseconds));
					_ = missing.Remove(recipient);
				}

				if (notes.GroupBy(n => (n.Kind, n.OtherUserId)).Any(g => g.Key.Kind == NotificationKinds.FriendshipEnded && g.Count() > ledger.EndCount(recipient, g.Key.OtherUserId)))
				{
					violations.Add($"duplicate friendship-ended notification for user {byId[recipient].Index}");
				}
			}

			if (missing.Count > 0)
			{
				await Task.Delay(1000, cancellationToken);
			}
		}

		violations.AddRange(missing.Select(m => $"user {byId[m.Key].Index} misses {string.Join(", ", m.Value.Select(v => v.Kind))}"));

		// Friendships symmetric; no pair pending both ways.
		var friends = new Dictionary<Guid, HashSet<Guid>>();
		var outgoing = new Dictionary<Guid, HashSet<Guid>>();
		await Parallel.ForEachAsync(living, new ParallelOptions { MaxDegreeOfParallelism = 256, CancellationToken = cancellationToken }, async (user, ct) =>
		{
			List<FriendDto> list = await client.AllPagesAsync("GET /me/friends", after => new ListFriendsRequest(user.Token, 100, after), 100, ct);
			List<FriendRequestDto> sent = await client.AllPagesAsync("GET /me/friend-requests",
				after => new ListFriendRequestsRequest(user.Token, FriendRequestDirections.Outgoing, 100, after), 100, ct);
			lock (friends)
			{
				friends[user.Id] = [.. list.Select(f => f.Id)];
				outgoing[user.Id] = [.. sent.Select(r => r.UserId)];
			}
		});

		foreach ((Guid user, HashSet<Guid> theirs) in friends)
		{
			foreach (Guid friend in theirs.Where(friend => friends.TryGetValue(friend, out HashSet<Guid>? back) && !back.Contains(user)))
			{
				violations.Add($"friendship {byId[user].Index}-{byId[friend].Index} is one-sided");
			}

			if (theirs.Overlaps(deleted))
			{
				violations.Add($"user {byId[user].Index} still lists a deleted friend");
			}
		}

		foreach ((Guid user, HashSet<Guid> sent) in outgoing)
		{
			foreach (Guid other in sent.Where(other => outgoing.TryGetValue(other, out HashSet<Guid>? back) && back.Contains(user)))
			{
				violations.Add($"requests pending both ways between {byId[user].Index} and {byId[other].Index}");
			}
		}

		// Blocks: the blocker is invisible to the blocked user (direct read for every block, the full list for 50).
		(Guid Blocker, Guid Blocked)[] blocks = [.. ledger.Blocks.Where(b => !deleted.Contains(b.Blocker) && !deleted.Contains(b.Blocked))];
		foreach ((Guid blocker, Guid blocked) in blocks)
		{
			(HttpStatusCode status, _) = await client.SendAsync("GET /users/{id}", () => new GetUserRequest(blocker, byId[blocked].Token), cancellationToken);
			if (status != HttpStatusCode.NotFound)
			{
				violations.Add($"user {byId[blocked].Index} sees its blocker {byId[blocker].Index} ({(int)status})");
			}
		}

		foreach ((Guid blocker, Guid blocked) in blocks.Take(50))
		{
			List<UserDto> visible = await client.AllPagesAsync("GET /users", after => new ListUsersRequest(byId[blocked].Token, 100, after), 1000, cancellationToken);
			if (visible.Any(user => user.Id == blocker))
			{
				violations.Add($"user {byId[blocked].Index} lists its blocker {byId[blocker].Index}");
			}
		}

		// Deleted accounts: tokens refused, invisible to others.
		VirtualUser? observer = living.FirstOrDefault();
		foreach (Guid gone in deleted)
		{
			(HttpStatusCode me, _) = await client.SendAsync("GET /me", () => new GetMeRequest(byId[gone].Token), cancellationToken);
			if (me != HttpStatusCode.Unauthorized)
			{
				violations.Add($"deleted user {byId[gone].Index} still authenticates ({(int)me})");
			}

			if (observer is not null)
			{
				(HttpStatusCode seen, _) = await client.SendAsync("GET /users/{id}", () => new GetUserRequest(gone, observer.Token), cancellationToken);
				if (seen != HttpStatusCode.NotFound)
				{
					violations.Add($"deleted user {byId[gone].Index} is still visible ({(int)seen})");
				}
			}
		}

		double[] sorted = [.. delays.Order()];
		return (violations, Metrics.Percentile(sorted, 0.50), Metrics.Percentile(sorted, 0.95));
	}
}
```

`Samples/Social.LoadTest/Report.cs`:

```csharp
using System.Globalization;
using System.Text;

namespace Social.LoadTest;

internal static class Report
{
	public static string Markdown(IReadOnlyList<StepResult> steps, string environment)
	{
		var text = new StringBuilder();
		_ = text.AppendLine(CultureInfo.InvariantCulture, $"# Social load test — {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm} UTC");
		_ = text.AppendLine().AppendLine(environment).AppendLine();
		_ = text.AppendLine("| Users | Duration | Requests | Requests/s | Retried 409 | Unexpected | Violations | Delivery p50 | Delivery p95 |");
		_ = text.AppendLine("|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
		foreach (StepResult step in steps)
		{
			_ = text.AppendLine(CultureInfo.InvariantCulture,
				$"| {step.Users} | {step.Elapsed.TotalSeconds:F1} s | {step.Requests} | {step.Requests / step.Elapsed.TotalSeconds:F0} | {step.Retries} | {step.Failures.Count} | {step.Violations.Count} | {step.DeliveryP50:F0} ms | {step.DeliveryP95:F0} ms |");
		}

		foreach (StepResult step in steps)
		{
			_ = text.AppendLine().AppendLine(CultureInfo.InvariantCulture, $"## {step.Users} users").AppendLine();
			_ = text.AppendLine("| Endpoint | Count | p50 ms | p95 ms | p99 ms | Statuses |").AppendLine("|---|---:|---:|---:|---:|---|");
			foreach (EndpointStats endpoint in step.Endpoints)
			{
				string statuses = string.Join(" ", endpoint.Statuses.OrderBy(s => s.Key).Select(s => $"{s.Key}×{s.Value}"));
				_ = text.AppendLine(CultureInfo.InvariantCulture,
					$"| {endpoint.Endpoint} | {endpoint.Count} | {endpoint.P50:F1} | {endpoint.P95:F1} | {endpoint.P99:F1} | {statuses} |");
			}

			foreach (string problem in step.Failures.Concat(step.Violations).Take(50))
			{
				_ = text.AppendLine(CultureInfo.InvariantCulture, $"- {problem}");
			}
		}

		return text.ToString();
	}
}
```

`Samples/Social.LoadTest/Program.cs`:

```csharp
using System.Rests;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using Social.LoadTest;

LoadOptions options = LoadOptions.FromEnvironment();
using var stop = new CancellationTokenSource(TimeSpan.FromHours(2));

var services = new ServiceCollection();
services.AddSingleton(new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = LoadJsonContext.Default });
services.AddXJsonSerializerContext();
services.AddXRestRequestComposers();
services.AddXRestResponseComposers();
services.ConfigureXRestClientOptions(o =>
{
	o.Timeout = TimeSpan.FromSeconds(120);
	o.EnableLogging = false;
});
services
	.AddXRestClient((_, http) =>
	{
		http.BaseAddress = options.Api;
		http.Timeout = TimeSpan.FromSeconds(130);
	})
	.UseSocketsHttpHandler((handler, _) =>
	{
		handler.MaxConnectionsPerServer = 1024;
		handler.PooledConnectionLifetime = TimeSpan.FromMinutes(5);
		handler.ConnectTimeout = TimeSpan.FromSeconds(15);
	})
	.RemoveAllLoggers();
await using ServiceProvider provider = services.BuildServiceProvider();
IRestClient rest = provider.GetRequiredService<IRestClient>();

using (var http = new HttpClient { BaseAddress = options.Api })
{
	for (int attempt = 0; ; attempt++)
	{
		try
		{
			using HttpResponseMessage health = await http.GetAsync(new Uri("/health", UriKind.Relative), stop.Token);
			if (health.IsSuccessStatusCode)
			{
				break;
			}
		}
		catch (HttpRequestException) when (attempt < 60)
		{
		}

		if (attempt >= 60)
		{
			Console.Error.WriteLine("The API is not healthy.");
			return 2;
		}

		await Task.Delay(1000, stop.Token);
	}
}

var results = new List<StepResult>();
foreach (int users in options.Steps)
{
	await Database.ResetAsync(options.Database, stop.Token);
	Console.WriteLine($"Step {users} users...");
	(Metrics metrics, Ledger ledger, VirtualUser[] registered, TimeSpan elapsed) = await new Journey(rest, options.Seed).RunAsync(users, stop.Token);
	var verifier = new Verifier(new SocialClient(rest, new Metrics()));
	(List<string> violations, double p50, double p95) = await verifier.VerifyAsync(registered, ledger, stop.Token);
	var step = new StepResult(users, elapsed, metrics.Snapshot(), metrics.Requests, metrics.Retries, metrics.Failures, violations, p50, p95);
	results.Add(step);
	Console.WriteLine($"  {step.Requests} requests in {elapsed.TotalSeconds:F1} s, {step.Failures.Count} unexpected, {violations.Count} violations");
}

string environment = $"API {options.Api}, {Environment.ProcessorCount} client cores, seed {options.Seed}, password iterations from the API configuration.";
Directory.CreateDirectory(options.Reports);
string file = Path.Combine(options.Reports, $"{DateTimeOffset.UtcNow:yyyyMMdd-HHmm}.md");
await File.WriteAllTextAsync(file, Report.Markdown(results, environment), stop.Token);
Console.WriteLine($"Report: {file}");

return results.Any(step => step.Failures.Count > 0 || step.Violations.Count > 0) ? 1 : 0;
```

`Samples/build/run.sh`:

```bash
#!/usr/bin/env bash
# Runs the load test in compose: db, the AOT API, the load client. STEPS and PASSWORD_ITERATIONS can be overridden.
# docker stats of the API are sampled every 5 seconds into reports/<time>-stats.csv.
# Usage: STEPS=100 bash Samples/build/run.sh
set -uo pipefail
cd "$(dirname "$0")/.."
mkdir -p reports
stamp=$(date -u +%Y%m%d-%H%M)
docker compose up -d --build db api
( while docker compose ps api --status running -q | grep -q .; do
    docker stats --no-stream --format '{{.Name}},{{.CPUPerc}},{{.MemUsage}}' $(docker compose ps -q api) >> "reports/$stamp-stats.csv"
    sleep 5
  done ) &
sampler=$!
docker compose --profile load run --rm --build loadtest; rc=$?
kill $sampler 2>/dev/null
docker compose down
echo "exit=$rc"
exit $rc
```

- [ ] **Step 7: Build and run the client tests, then a 100-user step**

Run: `bash Samples/build/test.sh "FullyQualifiedName~Social.LoadTest.Tests"` → `Passed! - Failed: 0`.
Run: `STEPS=100 PASSWORD_ITERATIONS=600000 bash Samples/build/run.sh`
Expected: `Step 100 users...`, `0 unexpected, 0 violations`, `Report: /reports/<time>.md`, `exit=0`. A violation names the users and the invariant: reproduce it in an API test (Tasks 6–8 style), fix the API, then rerun.

- [ ] **Step 8: Commit**

```bash
git add Samples
git commit -m "Samples: the load client — journeys through System.Rests, invariants checked after each step, report per endpoint

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 11: Full run and baseline

**Files:**
- Create: `Samples/README.md`, `Samples/reports/<time>.md` (the baseline produced by the run), `Samples/reports/<time>-stats.csv`

**Interfaces:**
- Consumes: everything above.
- Produces: a committed baseline report of the four steps, and the README.

- [ ] **Step 1: Run every step**

Run: `bash Samples/build/pack.sh && bash Samples/build/test.sh && bash Samples/build/aot.sh && bash Samples/build/run.sh`
Expected: tests green, AOT gate clean, and the load test ends with `exit=0` after the 100, 1 000, 5 000 and 10 000 steps. A failed step names its unexpected responses or violations in the report: reproduce in an API test, fix, rerun the steps.

- [ ] **Step 2: Write the README**

`Samples/README.md`:

```markdown
# Samples

## Social

A Native AOT minimal API — accounts, friendships, blocks, notifications, JWT — on the local Xpandables 10.1.0
packages, and its load test. Design: `docs/superpowers/specs/2026-10-06-social-aot-sample-design.md`.

Everything runs in Docker (the SDK image), from the repository root:

| Command | What it does |
|---|---|
| `bash Samples/build/pack.sh` | Packs the libraries into `../Nugets` and clears `Samples/.packages` (run after any library change). |
| `bash Samples/build/test.sh [filter]` | Builds the samples and runs their tests (API tests on a PostgreSQL container). |
| `bash Samples/build/aot.sh` | Publishes the API Native AOT; fails on any trim, AOT or generator warning. |
| `STEPS=100,1000 bash Samples/build/run.sh` | Runs the load test in compose; the report lands in `Samples/reports`. |

`PASSWORD_ITERATIONS` (default 600 000) sets the API's PBKDF2 count: registration and sign-in cost that much CPU each,
which dominates their latency in the report.

The load test fails (exit code 1) on any 5xx, wrong answer or broken invariant; latencies are reported, not gated.
```

- [ ] **Step 3: Commit the baseline**

```bash
git add Samples/README.md Samples/reports
git commit -m "Samples: README and the baseline load test report (100 to 10 000 users)

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

## Self-Review

1. **Spec coverage:**
   - **Projects:** Task 1 (isolation, packages) and Task 2 (contracts).
   - **Domain:** Task 3 (aggregates, pair id, snapshots via `IOriginator`).
   - **Rules table:** Task 3 (unit), and Tasks 5, 6 and 8 (HTTP).
   - **Read tables and notifications:** Tasks 4 and 6.
   - **API routes:** Tasks 5–8. **JWT and the deleted-account set:** Tasks 4, 5 and 8. **Passwords:** Task 5. **Errors:** every task maps through `Result`. **Correlation:** Task 4.
   - **Load journey, steps, verification and report:** Task 10. **Exit code:** Task 10. **Baseline:** Task 11. **AOT gate:** Task 9.
2. **Placeholder scan:** no "TBD"; every code step carries its code. The two conditional instructions (Task 4 Step 6 generated methods, Task 9 slim builder mappings) name the exact action.
3. **Type consistency:** the command type is `FriendshipCommand(Caller, Other, Action)` everywhere; `Paging.Page` signature as in Task 6; `Ledger.Ended/Blocked/Deleted/EndCount/ExpectedNotifications` as used by Journey and Verifier.
4. **Review Focus:** each focus line has its test.
   - Concurrency on a pair: `SimultaneousRequests_OnePending_NoServerError`.
   - E-mail case: `Register_SameEmailAnyCaseAndSpaces_Is409`.
   - Age boundary: `Register_Eighteen_Today_IsAccepted_Tomorrow_IsRefused` and `MinimumAgeTests`.
   - Self and unknown users: `Yourself_Is400_UnknownUser_Is404` and `DeletionTests`.
   - Paging input: `Users_PageSizeOutOfRange_Is400` and `Users_AfterTheLastId_IsAnEmptyPage`.
