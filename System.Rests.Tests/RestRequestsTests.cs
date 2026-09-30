using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>
/// The registry of request metadata (System.Rests R1). The types here are registered by hand: they do not implement
/// <see cref="IRestRequest"/>, so the generator leaves them alone.
/// </summary>
public sealed class RestRequestsTests
{
	[Fact]
	public void RegisteredRequest_ItsAttributeIsBuiltEachTime()
	{
		RestRequests.Register(new RestRequestMetadata(typeof(HandRegistered), static () => new RestGetAttribute("/hand")));

		Assert.True(RestRequests.TryGet(typeof(HandRegistered), out RestRequestMetadata? metadata));
		RestAttribute first = metadata.Attribute!();
		Assert.Equal("/hand", first.Path);
		Assert.NotSame(first, metadata.Attribute!());
	}

	[Fact] // Review Focus 2
	public void GenericRequest_FindsTheAttributeOfItsDefinition()
	{
		RestRequests.Register(new RestRequestMetadata(typeof(HandGeneric<>), static () => new RestGetAttribute("/generic")));

		Assert.True(RestRequests.TryGet(typeof(HandGeneric<int>), out RestRequestMetadata? metadata));
		Assert.Equal("/generic", metadata.Attribute!().Path);
	}

	[Fact]
	public void UnknownType_IsNotFound() =>
		Assert.False(RestRequests.TryGet(typeof(HandUnknown), out _));

	[Fact]
	public void StreamDeserializer_ByResultType_PrefersTheOneInDI()
	{
		RestRequests.Register(new RestRequestMetadata(
			typeof(HandStream),
			null,
			typeof(HandItem),
			static services => services.GetService(typeof(IRestStreamDeserializer<HandItem>)) as IRestStreamDeserializer
				?? new DefaultRestStreamDeserializer<HandItem>()));
		var custom = new CustomDeserializer();
		ServiceProvider withOverride = new ServiceCollection().AddSingleton<IRestStreamDeserializer<HandItem>>(custom).BuildServiceProvider();
		ServiceProvider without = new ServiceCollection().BuildServiceProvider();

		Assert.Same(custom, new RestStreamDeserializerFactory(withOverride).CreateDeserializer(typeof(HandItem)));
		Assert.IsType<DefaultRestStreamDeserializer<HandItem>>(new RestStreamDeserializerFactory(without).CreateDeserializer(typeof(HandItem)));
		Assert.Null(new RestStreamDeserializerFactory(without).CreateDeserializer(typeof(HandUnknown)));
	}

	[Fact]
	public void PagedDeserializer_ByResultType()
	{
		RestRequests.Register(new RestRequestMetadata(
			typeof(HandPaged),
			null,
			pagedResultType: typeof(HandPagedItem),
			pagedDeserializer: static _ => new DefaultRestStreamPagedDeserializer<HandPagedItem>()));

		Assert.IsType<DefaultRestStreamPagedDeserializer<HandPagedItem>>(
			new RestStreamPagedDeserializerFactory(new ServiceCollection().BuildServiceProvider()).CreateDeserializer(typeof(HandPagedItem)));
	}

	private sealed class HandRegistered;

	private sealed class HandGeneric<T>;

	private sealed class HandUnknown;

	private sealed class HandStream;

	private sealed class HandPaged;

	public sealed record HandItem(int Id);

	public sealed record HandPagedItem(int Id);

	private sealed class CustomDeserializer : IRestStreamDeserializer<HandItem>;
}
