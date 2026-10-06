using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Handlers;

using Microsoft.Extensions.DependencyInjection;

namespace AspNetCore.Net.Tests;

/// <summary>
/// The validation and unit-of-work behaviors for every request shape that can use them (final review: a command without
/// a response got neither), and their closed registrations.
/// </summary>
public sealed class BehaviorShapeTests
{
	// ---------------------------------------------------------------- void requests

	[Fact]
	public async Task VoidValidation_Failure_ThrowsWithoutRunningTheHandler()
	{
		ValidationBehavior<VoidCommand> behavior = new(new CompositeValidator<VoidCommand>([new FailingVoidValidator()]));
		bool ran = false;

		MultipleValidationException exception = await Assert.ThrowsAsync<MultipleValidationException>(() =>
			behavior.HandleAsync(new VoidCommand(), () => { ran = true; return ValueTask.CompletedTask; }, CancellationToken.None).AsTask());

		Assert.False(ran);
		Assert.Single(exception.ValidationResults);
	}

	[Fact]
	public async Task VoidUnitOfWork_Success_Commits()
	{
		AspNetCoreCorrectnessTests.TrackingTransaction transaction = new();
		DataUnitOfWorkBehavior<VoidCommand> behavior = new(new AspNetCoreCorrectnessTests.TrackingUnitOfWork(transaction));

		await behavior.HandleAsync(new VoidCommand(), () => ValueTask.CompletedTask, CancellationToken.None);

		Assert.True(transaction.Committed);
		Assert.True(transaction.Disposed);
	}

	[Fact]
	public async Task VoidUnitOfWork_HandlerThrows_IsNotCommitted()
	{
		AspNetCoreCorrectnessTests.TrackingTransaction transaction = new();
		DataUnitOfWorkBehavior<VoidCommand> behavior = new(new AspNetCoreCorrectnessTests.TrackingUnitOfWork(transaction));

		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			behavior.HandleAsync(new VoidCommand(), () => throw new InvalidOperationException("handler failed"), CancellationToken.None).AsTask());

		Assert.False(transaction.Committed);
		Assert.True(transaction.Disposed);
	}

	// ---------------------------------------------------------------- stream and paged requests

	[Fact]
	public async Task StreamValidation_Failure_ThrowsWithoutRunningTheHandler()
	{
		StreamValidationBehavior<StreamQuery, int> behavior = new(new CompositeValidator<StreamQuery>([new FailingStreamValidator()]));
		bool ran = false;

		await Assert.ThrowsAsync<MultipleValidationException>(async () =>
		{
			await foreach (int _ in behavior.HandleAsync(new StreamQuery(), () => { ran = true; return Items(); }, CancellationToken.None))
			{
			}
		});

		Assert.False(ran);
	}

	[Fact]
	public async Task StreamValidation_Success_StreamsTheItems()
	{
		StreamValidationBehavior<StreamQuery, int> behavior = new(new CompositeValidator<StreamQuery>([new PassingStreamValidator()]));
		List<int> items = [];

		await foreach (int item in behavior.HandleAsync(new StreamQuery(), Items, CancellationToken.None))
		{
			items.Add(item);
		}

		Assert.Equal([1, 2], items);
	}

	[Fact]
	public async Task PagedValidation_Failure_ThrowsWithoutRunningTheHandler()
	{
		PagedValidationBehavior<PagedQuery, int> behavior = new(new CompositeValidator<PagedQuery>([new FailingPagedValidator()]));
		bool ran = false;

		await Assert.ThrowsAsync<MultipleValidationException>(async () =>
		{
			await foreach (int _ in behavior.HandleAsync(
				new PagedQuery(),
				() => { ran = true; return AsyncPagedEnumerable.Create(Items()); },
				CancellationToken.None))
			{
			}
		});

		Assert.False(ran);
	}

	// ---------------------------------------------------------------- registrations

	[Fact]
	public void ClosedRegistrations_ForAVoidRequest_ResolveBothBehaviors()
	{
		ServiceCollection services = new();
		services.AddScoped<IDataUnitOfWork>(_ => new AspNetCoreCorrectnessTests.TrackingUnitOfWork(new AspNetCoreCorrectnessTests.TrackingTransaction()))
			.AddXValidator<VoidCommand, FailingVoidValidator>()
			.AddXValidationBehavior<VoidCommand>()
			.AddXDataUnitOfWorkBehavior<VoidCommand>()
			.AddXDataUnitOfWorkBehavior<VoidCommand>();
		using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
		using IServiceScope scope = provider.CreateScope();

		IPipelineBehavior<VoidCommand>[] behaviors = [.. scope.ServiceProvider.GetServices<IPipelineBehavior<VoidCommand>>()];

		Assert.Equal(2, behaviors.Length);
		Assert.Contains(behaviors, behavior => behavior is ValidationBehavior<VoidCommand>);
		Assert.Contains(behaviors, behavior => behavior is DataUnitOfWorkBehavior<VoidCommand>);
	}

	[Fact]
	public void ClosedRegistrations_ForStreamAndPagedRequests_ResolveTheValidationBehavior()
	{
		ServiceCollection services = new();
		services.AddXValidator<StreamQuery, PassingStreamValidator>()
			.AddXValidator<PagedQuery, FailingPagedValidator>()
			.AddXStreamValidationBehavior<StreamQuery, int>()
			.AddXStreamPagedValidationBehavior<PagedQuery, int>();
		using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
		using IServiceScope scope = provider.CreateScope();

		Assert.IsType<StreamValidationBehavior<StreamQuery, int>>(
			Assert.Single(scope.ServiceProvider.GetServices<IStreamPipelineBehavior<StreamQuery, int>>()));
		Assert.IsType<PagedValidationBehavior<PagedQuery, int>>(
			Assert.Single(scope.ServiceProvider.GetServices<IStreamPagedPipelineBehavior<PagedQuery, int>>()));
	}

	[Fact]
	public async Task ValidationBehavior_WithoutAValidator_ThrowsNamingTheRegistration()
	{
		// As the endpoint validator: a request that requires validation and has no validator is a configuration error,
		// not a request that passes unvalidated. The empty composite reports it when the request is validated.
		ServiceCollection services = new();
		services.AddXValidationBehavior<VoidCommand>();
		using ServiceProvider provider = services.BuildServiceProvider();
		using IServiceScope scope = provider.CreateScope();
		IPipelineBehavior<VoidCommand> behavior = Assert.Single(scope.ServiceProvider.GetServices<IPipelineBehavior<VoidCommand>>());

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
			behavior.HandleAsync(new VoidCommand(), () => ValueTask.CompletedTask, CancellationToken.None).AsTask());

		Assert.Contains("services.AddXValidator<VoidCommand, VoidCommandValidator>()", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task ValidationBehavior_WithTwoValidators_RunsBoth()
	{
		ServiceCollection services = new();
		services.AddXValidator<VoidCommand, FailingVoidValidator>()
			.AddXValidator<VoidCommand, AnotherFailingVoidValidator>()
			.AddXValidationBehavior<VoidCommand>();
		using ServiceProvider provider = services.BuildServiceProvider();
		using IServiceScope scope = provider.CreateScope();
		IPipelineBehavior<VoidCommand> behavior = Assert.Single(scope.ServiceProvider.GetServices<IPipelineBehavior<VoidCommand>>());

		MultipleValidationException exception = await Assert.ThrowsAsync<MultipleValidationException>(() =>
			behavior.HandleAsync(new VoidCommand(), () => ValueTask.CompletedTask, CancellationToken.None).AsTask());

		Assert.Equal(2, exception.ValidationResults.Count);
	}

	// ---------------------------------------------------------------- helpers

	private static async IAsyncEnumerable<int> Items()
	{
		await Task.Yield();
		yield return 1;
		yield return 2;
	}

	public sealed record VoidCommand : IRequest, IRequiresValidation, IRequiresDataUnitOfWork;

	public sealed record StreamQuery : IStreamRequest<int>, IRequiresValidation;

	public sealed record PagedQuery : IStreamPagedRequest<int>, IRequiresValidation;

	internal sealed class FailingVoidValidator : Validator<VoidCommand>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(VoidCommand instance) => [new ValidationResult("first")];
	}

	internal sealed class AnotherFailingVoidValidator : Validator<VoidCommand>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(VoidCommand instance) => [new ValidationResult("second")];
	}

	internal sealed class FailingStreamValidator : Validator<StreamQuery>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(StreamQuery instance) => [new ValidationResult("invalid")];
	}

	internal sealed class PassingStreamValidator : Validator<StreamQuery>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(StreamQuery instance) => [];
	}

	internal sealed class FailingPagedValidator : Validator<PagedQuery>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(PagedQuery instance) => [new ValidationResult("invalid")];
	}
}
