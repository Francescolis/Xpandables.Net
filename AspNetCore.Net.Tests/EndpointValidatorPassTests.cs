namespace AspNetCore.Net.Tests;

using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Results;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// The endpoint validator validates what requires it at the cost of the validators, and merges the failures of every
/// argument.
/// </summary>
public sealed class EndpointValidatorPassTests
{
	private static ServiceProvider Services() => new ServiceCollection()
		.AddXResultEndpointValidator()
		.AddXValidator<Order, OrderValidator>()
		.AddXValidator<Customer, CustomerValidator>()
		.BuildServiceProvider();

	private static readonly EndpointFilterDelegate Next = static _ => ValueTask.FromResult<object?>("ran");

	[Fact]
	public async Task OneArgument_CostsTheValidatorAlone()
	{
		using ServiceProvider services = Services();
		using IServiceScope scope = services.CreateScope();
		var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
		IResultEndpointValidator validator = scope.ServiceProvider.GetRequiredService<IResultEndpointValidator>();
		IValidatorProvider provider = scope.ServiceProvider.GetRequiredService<IValidatorProvider>();
		var order = new Order { Id = 1 };
		var invocation = new DefaultEndpointFilterInvocationContext(context, 42, order);

		long endpoint = await LeastCostAsync(() => validator.ValidateAsync(invocation, Next));
		// The validator resolved and run by hand: what any endpoint validation does.
		long direct = await LeastCostAsync(async () => await provider.GetRequiredValidator(typeof(Order)).ValidateAsync(order).ConfigureAwait(false));

		Assert.True(endpoint - direct <= 64, $"endpoint validator {endpoint}, validator alone {direct}");
		Assert.Equal("ran", await validator.ValidateAsync(invocation, Next));
	}

	[Fact]
	public async Task NoArgument_RunsTheEndpoint()
	{
		using ServiceProvider services = Services();
		using IServiceScope scope = services.CreateScope();
		var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };

		object? value = await scope.ServiceProvider.GetRequiredService<IResultEndpointValidator>()
			.ValidateAsync(new DefaultEndpointFilterInvocationContext(context, 42, "text"), Next);

		Assert.Equal("ran", value);
	}

	[Fact]
	public void NoValidatedArgument_ReturnsTheEndpointsOwnTask()
	{
		using ServiceProvider services = Services();
		using IServiceScope scope = services.CreateScope();
		var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
		var pending = new TaskCompletionSource<object?>();
		ValueTask<object?> endpointTask = new(pending.Task);

		ValueTask<object?> returned = scope.ServiceProvider.GetRequiredService<IResultEndpointValidator>()
			.ValidateAsync(new DefaultEndpointFilterInvocationContext(context, 42, "text"), _ => endpointTask);

		// Pending, and the very task of the endpoint: the filter has no state machine of its own.
		Assert.False(returned.IsCompleted);
		Assert.Equal(endpointTask, returned);
	}

	[Fact]
	public async Task TwoInvalidArguments_AreMerged_TheSpecificStatusKept()
	{
		using ServiceProvider services = Services();
		using IServiceScope scope = services.CreateScope();
		var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };

		object? value = await scope.ServiceProvider.GetRequiredService<IResultEndpointValidator>().ValidateAsync(
			new DefaultEndpointFilterInvocationContext(context, new Order { Id = 0 }, new Customer { Name = "" }), Next);

		Result failure = Assert.IsAssignableFrom<IResult>(value) is { } response
			? (Result)response.GetType().GetProperty("Result")!.GetValue(response)!
			: throw new InvalidOperationException();
		Assert.Equal(HttpStatusCode.Conflict, failure.StatusCode);
		Assert.Equal(["id", "Name"], failure.Errors.Select(static entry => entry.Key));
	}

	[Fact]
	public async Task ArgumentWithoutValidator_Throws_BeforeAnyValidatorRuns()
	{
		using ServiceProvider services = new ServiceCollection().AddXResultEndpointValidator().AddXValidator<Order, CountingOrderValidator>().BuildServiceProvider();
		using IServiceScope scope = services.CreateScope();
		var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };

		await Assert.ThrowsAsync<InvalidOperationException>(async () =>
			await scope.ServiceProvider.GetRequiredService<IResultEndpointValidator>().ValidateAsync(
				new DefaultEndpointFilterInvocationContext(context, new Order { Id = 1 }, new Customer { Name = "x" }), Next));
		Assert.Equal(0, CountingOrderValidator.Runs);
	}

	private static async Task<long> LeastCostAsync(Func<ValueTask<object?>> run)
	{
		long least = long.MaxValue;
		for (int round = 0; round < 5; round++)
		{
			long before = GC.GetAllocatedBytesForCurrentThread();
			ValueTask<object?> pending = run();
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
			Assert.True(pending.IsCompleted);
			_ = await pending;
		}

		return least;
	}

	public sealed class Order : IRequiresValidation
	{
		public int Id { get; init; }
	}

	public sealed class Customer : IRequiresValidation
	{
		public string Name { get; init; } = "";
	}

	public sealed class OrderValidator : Validator<Order>
	{
		private static readonly IReadOnlyCollection<ValidationResult> Valid = [];

		public override IReadOnlyCollection<ValidationResult> Validate(Order instance) =>
			instance.Id > 0 ? Valid : [new ValidationResult("The Id field is required.", ["Id"])];
	}

	/// <summary>Counts its runs for the one test that reads the count: OrderValidator is shared with tests of other classes,
	/// which run in parallel and would move a shared count.</summary>
	public sealed class CountingOrderValidator : Validator<Order>
	{
		internal static int Runs;

		public override IReadOnlyCollection<ValidationResult> Validate(Order instance)
		{
			Interlocked.Increment(ref Runs);
			return [];
		}
	}

	public sealed class CustomerValidator : Validator<Customer>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(Customer instance) =>
			instance.Name.Length > 0 ? [] : throw new ResultException(Result.Conflict("Name", "The name is taken."));
	}
}
