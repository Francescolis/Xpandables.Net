#pragma warning disable XVA001 // the private nested validator fixtures are registered by hand, not by the generator

namespace AspNetCore.Net.Tests;

using System.ComponentModel.DataAnnotations;

using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Calling a registration twice registers once; a decorated validator is not registered again.</summary>
public sealed class AspNetCoreRegistrationTests
{
	[Fact]
	public void Middlewares_AndLazyResolution_CalledTwice_RegisterOnce()
	{
		var services = new ServiceCollection();
		services.AddXResultMiddleware().AddXResultMiddleware();
		services.AddXEventContextMiddleware<ProbeMiddleware>().AddXEventContextMiddleware<ProbeMiddleware>();
		services.AddXLazyResolved().AddXLazyResolved();

		Assert.Single(services, static descriptor => descriptor.ServiceType == typeof(ResultMiddleware));
		Assert.Single(services, static descriptor => descriptor.ServiceType == typeof(ProbeMiddleware));
		Assert.Single(services, static descriptor => descriptor.ServiceType == typeof(Lazy<>));
	}

	[Fact]
	public void Validator_RegisteredAgainAfterADecoration_StaysSingle()
	{
		var services = new ServiceCollection();
		services.AddXValidator<ProbeEntity, ProbeValidator>();
		services.XTryDecorate<IValidator<ProbeEntity>>((inner, _) => inner);
		services.AddXValidator<ProbeEntity, ProbeValidator>();

		Assert.Single(services, static descriptor => descriptor.ServiceType == typeof(IValidator<ProbeEntity>) && !descriptor.IsKeyedService);
	}

	private sealed record ProbeEntity : IRequiresValidation;

	private sealed class ProbeValidator : Validator<ProbeEntity>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(ProbeEntity instance) => [];
	}

	private sealed class ProbeMiddleware : Microsoft.AspNetCore.Http.IMiddleware
	{
		public Task InvokeAsync(Microsoft.AspNetCore.Http.HttpContext context, Microsoft.AspNetCore.Http.RequestDelegate next) => next(context);
	}
}
