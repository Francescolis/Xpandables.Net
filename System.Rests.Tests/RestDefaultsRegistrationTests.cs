using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>R2: the defaults never shadow a custom registration; every AddXRestClient overload registers them.</summary>
public sealed class RestDefaultsRegistrationTests
{
	[Fact]
	public void CustomRegistrations_MadeFirst_AreNotShadowedByAddXRestClient()
	{
		var services = new ServiceCollection();
		services.AddXRestRequestFactory<CustomRequestFactory>()
			.AddXRestResponseFactory<CustomResponseFactory>()
			.AddXRestAttributeProvider<CustomAttributeProvider>();
		services.AddXRestClient((_, _) => { });

		using ServiceProvider provider = services.BuildServiceProvider();

		Assert.IsType<CustomRequestFactory>(provider.GetRequiredService<IRestRequestFactory>());
		Assert.IsType<CustomResponseFactory>(provider.GetRequiredService<IRestResponseFactory>());
		Assert.IsType<CustomAttributeProvider>(provider.GetRequiredService<IRestAttributeProvider>());
	}

	[Fact]
	public void CustomRegistrations_MadeAfter_Win()
	{
		var services = new ServiceCollection();
		services.AddXRestClient((_, _) => { });
		services.AddXRestRequestFactory<CustomRequestFactory>();

		using ServiceProvider provider = services.BuildServiceProvider();

		Assert.IsType<CustomRequestFactory>(provider.GetRequiredService<IRestRequestFactory>());
	}

	[Fact]
	public void AddXRestClient_OfServiceAndClient_RegistersTheDefaults()
	{
		var services = new ServiceCollection();
		services.AddXRestClient<IRestClient, RestClient>((_, _) => { });

		using ServiceProvider provider = services.BuildServiceProvider();

		Assert.IsType<RestRequestFactory>(provider.GetService<IRestRequestFactory>());
		Assert.IsType<RestResponseFactory>(provider.GetService<IRestResponseFactory>());
		Assert.IsType<RestAttributeProvider>(provider.GetService<IRestAttributeProvider>());
	}

	[Fact]
	public void Defaults_AddedTwice_AreRegisteredOnce()
	{
		var services = new ServiceCollection();
		services.AddXRestRequestFactory().AddXRestRequestFactory();

		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IRestRequestFactory));
	}

	private sealed class CustomRequestFactory : IRestRequestFactory
	{
		public ValueTask<RestRequest> CreateRequestAsync(RestRequestContext context, CancellationToken cancellationToken = default) =>
			throw new NotSupportedException();
	}

	private sealed class CustomResponseFactory : IRestResponseFactory
	{
		public ValueTask<RestResponse> CreateResponseAsync(RestResponseContext context, CancellationToken cancellationToken = default) =>
			throw new NotSupportedException();
	}

	private sealed class CustomAttributeProvider : IRestAttributeProvider
	{
		public RestAttribute GetRestAttribute(IRestRequest request, IServiceProvider serviceProvider) =>
			throw new NotSupportedException();
	}
}
