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

using System.ComponentModel.DataAnnotations;
using System.Handlers;
using System.IO.Pipelines;
using System.Optionals;
using System.Results;
using System.Rests;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using Microsoft.Extensions.DependencyInjection;

namespace WasmProbe;

/// <summary>
/// Calls async methods of each client library on the Mono WebAssembly runtime. A runtime-async method (compiled with
/// <c>runtime-async=on</c>) fails there, so each stage passes only if the browser build of the package was selected.
/// </summary>
internal static class Program
{
	private static async Task<int> Main()
	{
		try
		{
			Console.WriteLine($"WASM probe on {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription} ({System.Runtime.InteropServices.RuntimeInformation.OSDescription})");

			await StageAsync("net", ExerciseNetAsync).ConfigureAwait(false);
			await StageAsync("async-paged", ExerciseAsyncPagedAsync).ConfigureAwait(false);
			await StageAsync("handlers", ExerciseHandlersAsync).ConfigureAwait(false);
			await StageAsync("validations", ExerciseValidationsAsync).ConfigureAwait(false);
			await StageAsync("rests", ExerciseRestsAsync).ConfigureAwait(false);

			Console.WriteLine("WASM probe: all exercises completed.");
			return 0;
		}
		catch (Exception exception)
		{
			Console.Error.WriteLine($"WASM probe FAILED: {exception}");
			return 1;
		}
	}

	private static async Task StageAsync(string name, Func<Task> exercise)
	{
		Console.WriteLine($"[{name}] start");
		await exercise().ConfigureAwait(false);
		Console.WriteLine($"[{name}] ok");
	}

	// Xpandables.Net: Result.TryAsync and Optional's FirstOrEmptyAsync run async code of the library.
	private static async Task ExerciseNetAsync()
	{
		Result<int> success = await CountAsync().TryAsync().ConfigureAwait(false);
		Require(success.IsSuccess && success.Value == 3, "Result.TryAsync success");

		Result<int> failure = await FailAsync().TryAsync().ConfigureAwait(false);
		Require(!failure.IsSuccess, "Result.TryAsync failure");

		Optional<int> first = await Numbers().FirstOrEmptyAsync(static n => n > 1).ConfigureAwait(false);
		Require(first.IsNotEmpty && first.Value == 2, "Optional FirstOrEmptyAsync");

		static async Task<int> CountAsync()
		{
			await Task.Yield();
			return 3;
		}

		static async Task<int> FailAsync()
		{
			await Task.Yield();
			throw new InvalidOperationException("probe");
		}
	}

	// Xpandables.AsyncPaged: paged enumeration, paged LINQ, and a JSON round trip through a pipe.
	private static async Task ExerciseAsyncPagedAsync()
	{
		await using IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(
			Numbers(),
			_ => ValueTask.FromResult(Pagination.FromTotalCount(3)));

		Pagination pagination = await paged.GetPaginationAsync().ConfigureAwait(false);
		Require(pagination.TotalCount == 3, "paged pagination");

		List<string> projected = [];
		await foreach (string item in paged.Where(static n => n > 1).Select(static n => $"n{n}").ConfigureAwait(false))
		{
			projected.Add(item);
		}

		Require(projected is ["n2", "n3"], "paged LINQ chain");

		Pipe pipe = new();
		IAsyncPagedEnumerable<ProbeItem> items = AsyncPagedEnumerable.Create(
			Items(),
			_ => ValueTask.FromResult(Pagination.FromTotalCount(2)));
		await JsonSerializerExtensions.SerializeAsyncPaged(pipe.Writer, items, ProbeJsonContext.Default.ProbeItem).ConfigureAwait(false);
		await pipe.Writer.CompleteAsync().ConfigureAwait(false);

		await using IAsyncPagedEnumerable<ProbeItem?> read = JsonDeserializerExtensions.DeserializeAsyncPagedEnumerable(
			pipe.Reader,
			ProbeJsonContext.Default.ProbeItem);
		List<ProbeItem?> roundTrip = [];
		await foreach (ProbeItem? item in read.ConfigureAwait(false))
		{
			roundTrip.Add(item);
		}

		Require(roundTrip.Count == 2 && roundTrip[0]?.Name == "first", "paged JSON round trip");
	}

	// Xpandables.Handlers: the mediator's request, stream and paged-stream dispatch.
	private static async Task ExerciseHandlersAsync()
	{
		ServiceCollection services = new();
		services.AddXMediator();
		services.AddXRequestHandler<ProbeRequest, string, ProbeHandler>();
		services.AddXStreamRequestHandler<ProbeStreamRequest, int, ProbeStreamHandler>();
		services.AddXStreamPagedRequestHandler<ProbePagedRequest, int, ProbePagedHandler>();

		await using ServiceProvider provider = services.BuildServiceProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		string response = await mediator.SendAsync<ProbeRequest, string>(new ProbeRequest()).ConfigureAwait(false);
		Require(response == "probe", "mediator request");

		int streamed = 0;
		await foreach (int _ in mediator.CreateStreamAsync<ProbeStreamRequest, int>(new ProbeStreamRequest()).ConfigureAwait(false))
		{
			streamed++;
		}

		Require(streamed == 3, "mediator stream");

		await using IAsyncPagedEnumerable<int> paged = mediator.CreateStreamPagedAsync<ProbePagedRequest, int>(new ProbePagedRequest());
		Pagination pagination = await paged.GetPaginationAsync().ConfigureAwait(false);
		Require(pagination.TotalCount == 3, "mediator paged stream");
	}

	// Xpandables.Validations: the generated attribute validator composed with a rule, validated asynchronously.
	private static async Task ExerciseValidationsAsync()
	{
		ServiceCollection services = new();
		_ = services.AddXWasmProbeValidators();

		await using ServiceProvider provider = services.BuildServiceProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IValidator validator = scope.ServiceProvider.GetRequiredService<IValidatorProvider>().GetRequiredValidator(typeof(ProbeOrder));

		IReadOnlyCollection<ValidationResult> invalid = await validator.ValidateAsync(new ProbeOrder()).ConfigureAwait(false);
		Require(invalid.Count == 2, $"attribute errors ({invalid.Count})");

		IReadOnlyCollection<ValidationResult> rejected = await validator.ValidateAsync(new ProbeOrder { Name = "probe", Quantity = 7 }).ConfigureAwait(false);
		Require(rejected.Count == 1, $"the rule runs once the attributes pass ({rejected.Count})");

		IReadOnlyCollection<ValidationResult> valid = await validator.ValidateAsync(new ProbeOrder { Name = "probe", Quantity = 3 }).ConfigureAwait(false);
		Require(valid.Count == 0, $"valid order ({valid.Count})");
	}

	// Xpandables.Rests: generated requests sent through RestClient over a stub handler (no network in the probe).
	private static async Task ExerciseRestsAsync()
	{
		ServiceCollection services = new();
		services.AddSingleton<IJsonSerializerContext>(new ProbeSerializerContext());
		services.AddXRestAttributeProvider().AddXRestRequestFactory().AddXRestResponseFactory()
			.AddXRestRequestComposers().AddXRestResponseComposers();
		services.AddXRestClient<RestClient>((_, http) => http.BaseAddress = new Uri("http://probe/"))
			.ConfigurePrimaryHttpMessageHandler(() => new ProbeRestHandler());

		await using ServiceProvider provider = services.BuildServiceProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IRestClient client = scope.ServiceProvider.GetRequiredService<IRestClient>();

		using RestResponse item = await client.SendAsync(new ProbeGetItemRequest()).ConfigureAwait(false);
		Require(item.Result.GetObjectValue() is ProbeItem { Name: "first" }, "rest request");

		using RestResponse paged = await client.SendAsync(new ProbePagedItemsRequest()).ConfigureAwait(false);
		var pagedItems = (IAsyncPagedEnumerable<ProbeItem?>)paged.Result.GetObjectValue()!;
		Pagination pagination = await pagedItems.GetPaginationAsync().ConfigureAwait(false);
		int count = 0;
		await foreach (ProbeItem? _ in pagedItems.ConfigureAwait(false))
		{
			count++;
		}

		Require(pagination.TotalCount == 2 && count == 2, "rest paged request");
	}

	private static async IAsyncEnumerable<int> Numbers()
	{
		for (int i = 1; i <= 3; i++)
		{
			await Task.Yield();
			yield return i;
		}
	}

	private static async IAsyncEnumerable<ProbeItem> Items()
	{
		await Task.Yield();
		yield return new ProbeItem { Id = 1, Name = "first" };
		yield return new ProbeItem { Id = 2, Name = "second" };
	}

	private static void Require(bool condition, string what)
	{
		if (!condition)
		{
			throw new InvalidOperationException($"Check failed: {what}.");
		}
	}
}

internal sealed record ProbeItem
{
	public int Id { get; init; }
	public string? Name { get; init; }
}

[JsonSerializable(typeof(ProbeItem))]
internal sealed partial class ProbeJsonContext : JsonSerializerContext;

internal sealed class ProbeSerializerContext : IJsonSerializerContext
{
	public JsonSerializerOptions SerializerOptions => ProbeJsonContext.Default.Options;

	public JsonTypeInfo ResolveJsonTypeInfo(Type type) =>
		ProbeJsonContext.Default.GetTypeInfo(type)
		?? throw new InvalidOperationException($"No JsonTypeInfo registered for type '{type.FullName}'.");
}

internal sealed record ProbeRequest : IRequest<string>;

internal sealed class ProbeHandler : IRequestHandler<ProbeRequest, string>
{
	public async ValueTask<string> HandleAsync(ProbeRequest request, CancellationToken cancellationToken)
	{
		await Task.Yield();
		return "probe";
	}
}

internal sealed record ProbeStreamRequest : IStreamRequest<int>;

internal sealed class ProbeStreamHandler : IStreamRequestHandler<ProbeStreamRequest, int>
{
	public async IAsyncEnumerable<int> HandleAsync(
		ProbeStreamRequest request,
		[System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		for (int i = 0; i < 3; i++)
		{
			await Task.Yield();
			yield return i;
		}
	}
}

internal sealed record ProbePagedRequest : IStreamPagedRequest<int>;

internal sealed class ProbePagedHandler : IStreamPagedRequestHandler<ProbePagedRequest, int>
{
	public IAsyncPagedEnumerable<int> HandleAsync(ProbePagedRequest request, CancellationToken cancellationToken = default) =>
		AsyncPagedEnumerable.Create(Source(), _ => ValueTask.FromResult(Pagination.FromTotalCount(3)));

	private static async IAsyncEnumerable<int> Source()
	{
		for (int i = 0; i < 3; i++)
		{
			await Task.Yield();
			yield return i;
		}
	}
}

internal sealed record ProbeOrder : IRequiresValidation
{
	[Required] public string? Name { get; init; }
	[Range(1, 10)] public int Quantity { get; init; }
}

/// <summary>Runs once ProbeOrder's attributes pass; it rejects a quantity the attributes allow.</summary>
internal sealed class ProbeOrderRule : Validator<ProbeOrder>
{
	public override IReadOnlyCollection<ValidationResult> Validate(ProbeOrder instance) =>
		instance.Quantity == 7 ? [new ValidationResult("the rule rejects seven")] : [];
}

[RestGet("/item")]
internal sealed partial class ProbeGetItemRequest : IRestRequestResult<ProbeItem>;

[RestGet("/paged")]
internal sealed partial class ProbePagedItemsRequest : IRestRequestStreamPaged<ProbeItem>;

internal sealed class ProbeRestHandler : HttpMessageHandler
{
	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
		Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
		{
			Content = new StringContent(
				request.RequestUri!.AbsolutePath.EndsWith("/paged", StringComparison.Ordinal)
					? """{"pagination":{"totalCount":2,"pageSize":2,"currentPage":1,"continuationToken":null},"items":[{"Id":1,"Name":"first"},{"Id":2,"Name":"second"}]}"""
					: """{"Id":1,"Name":"first"}""",
				System.Text.Encoding.UTF8,
				"application/json"),
		});
}
