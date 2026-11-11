/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Handlers.Generated;
using System.Security.Authentication;
using System.Security.Claims;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

/// <summary>A request's markers decide its built-in behaviors; the registration takes no flags.</summary>
public sealed class MarkerRegistrationTests
{
	[Fact]
	public async Task GeneratedRegistration_RefusesAnUnauthenticatedCaller_WithoutAnyArgument()
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddSingleton<IPipelinePrincipalAccessor>(new FixedPrincipalAccessor(new ClaimsPrincipal(new ClaimsIdentity())));
		services.AddXSystemHandlersTestsHandlers();
		await using ServiceProvider provider = services.BuildServiceProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		await Assert.ThrowsAsync<AuthenticationException>(async () =>
			await scope.ServiceProvider.GetRequiredService<IMediator>().SendAsync<GuardedQuery, string>(new GuardedQuery()));
	}

	[Fact]
	public void GeneratedRegistration_RegistersTheExceptionBehaviorWithAnExceptionHandler()
	{
		var services = new ServiceCollection();

		services.AddXSystemHandlersTestsHandlers();

		Assert.Contains(services, d => d.ImplementationType == typeof(ExceptionBehavior<RecoveredQuery, string>));
		Assert.Contains(services, d => d.ImplementationType == typeof(RecoveredQueryFailure));
	}

	[Fact]
	public void ExceptionHandlerRegistration_AddsTheExceptionBehaviorOfItsShape()
	{
		var services = new ServiceCollection();

		services.AddXRequestHandlerException<GuardedCommand, GuardedCommandFailure>();
		services.AddXRequestHandlerException<GuardedQuery, string, GuardedQueryFailure>();
		services.AddXStreamRequestHandlerException<GuardedStream, int, GuardedStreamFailure>();
		services.AddXStreamPagedRequestHandlerException<GuardedPages, int, GuardedPagesFailure>();

		Assert.Contains(services, d => d.ImplementationType == typeof(ExceptionBehavior<GuardedCommand>));
		Assert.Contains(services, d => d.ImplementationType == typeof(ExceptionBehavior<GuardedQuery, string>));
		Assert.Contains(services, d => d.ImplementationType == typeof(StreamExceptionBehavior<GuardedStream, int>));
		Assert.Contains(services, d => d.ImplementationType == typeof(PagedExceptionBehavior<GuardedPages, int>));
	}
}

internal sealed class ExcludeFromRegistrationAttribute : Attribute;

public sealed class FixedPrincipalAccessor(ClaimsPrincipal principal) : IPipelinePrincipalAccessor
{
	public ClaimsPrincipal? Principal => principal;
}

public sealed record GuardedQuery : IRequest<string>, IAuthorizedRequest;

public sealed class GuardedQueryHandler : IRequestHandler<GuardedQuery, string>
{
	public ValueTask<string> HandleAsync(GuardedQuery request, CancellationToken cancellationToken = default) => ValueTask.FromResult("secret");
}

public sealed record GuardedCommand : IRequest;

public sealed record GuardedStream : IStreamRequest<int>;

public sealed record GuardedPages : IStreamPagedRequest<int>;

[ExcludeFromRegistration]
public sealed class GuardedCommandFailure : IRequestHandlerException<GuardedCommand>
{
	public ValueTask HandleAsync(GuardedCommand request, Exception exception, CancellationToken cancellationToken = default) => default;
}

[ExcludeFromRegistration]
public sealed class GuardedQueryFailure : IRequestHandlerException<GuardedQuery, string>
{
	public ValueTask<string> HandleAsync(GuardedQuery request, Exception exception, CancellationToken cancellationToken = default) => ValueTask.FromResult("fallback");
}

[ExcludeFromRegistration]
public sealed class GuardedStreamFailure : IRequestHandlerException<GuardedStream, int>
{
	public ValueTask<int> HandleAsync(GuardedStream request, Exception exception, CancellationToken cancellationToken = default) => ValueTask.FromResult(-1);
}

[ExcludeFromRegistration]
public sealed class GuardedPagesFailure : IRequestHandlerException<GuardedPages, int>
{
	public ValueTask<int> HandleAsync(GuardedPages request, Exception exception, CancellationToken cancellationToken = default) => ValueTask.FromResult(-1);
}

public sealed record RecoveredQuery : IRequest<string>;

public sealed class RecoveredQueryHandler : IRequestHandler<RecoveredQuery, string>
{
	public ValueTask<string> HandleAsync(RecoveredQuery request, CancellationToken cancellationToken = default) => ValueTask.FromResult("ok");
}

public sealed class RecoveredQueryFailure : IRequestHandlerException<RecoveredQuery, string>
{
	public ValueTask<string> HandleAsync(RecoveredQuery request, Exception exception, CancellationToken cancellationToken = default) => ValueTask.FromResult("fallback");
}
