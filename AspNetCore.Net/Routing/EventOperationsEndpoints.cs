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
using System.Events.IntegrationEvents;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Routing;

/// <summary>
/// Maps the operations endpoints of the Xpandables.Events dead letters: the parked outbox events and the suspended inbox
/// receipts (list, requeue one or all, purge), and the outbox counts. Every endpoint requires the given authorization
/// policy. The handlers are plain <see cref="RequestDelegate"/>s writing source-generated JSON: Native AOT compatible.
/// </summary>
public static class EventOperationsEndpoints
{
	/// <summary>
	/// Maps, under <paramref name="prefix"/>:
	/// <list type="bullet">
	/// <item><c>GET outbox</c>: the pending and parked counts;</item>
	/// <item><c>GET outbox/parked?skip=&amp;take=</c>, <c>POST outbox/parked/{eventId}/requeue</c>,
	/// <c>POST outbox/parked/requeue</c>, <c>DELETE outbox/parked?olderThan=</c>;</item>
	/// <item><c>GET inbox/suspended?consumer=&amp;skip=&amp;take=</c>, <c>POST inbox/suspended/{eventId}/requeue?consumer=</c>,
	/// <c>POST inbox/suspended/requeue?consumer=</c>, <c>DELETE inbox/suspended?olderThan=&amp;consumer=</c>.</item>
	/// </list>
	/// A requeue or a purge done twice changes nothing more: the operations are idempotent.
	/// </summary>
	/// <param name="endpoints">The route builder.</param>
	/// <param name="policy">The authorization policy every endpoint requires: no anonymous operations endpoint can be mapped.</param>
	/// <param name="prefix">The route prefix (<c>/_ops/events</c> by default).</param>
	/// <returns>The group, for more conventions.</returns>
	/// <exception cref="ArgumentException"><paramref name="policy"/> is null or whitespace.</exception>
	public static RouteGroupBuilder MapXEventOperations(this IEndpointRouteBuilder endpoints, string policy, string prefix = "/_ops/events")
	{
		ArgumentNullException.ThrowIfNull(endpoints);
		ArgumentException.ThrowIfNullOrWhiteSpace(policy);
		ArgumentException.ThrowIfNullOrWhiteSpace(prefix);

		RouteGroupBuilder group = endpoints.MapGroup(prefix);
		_ = group.RequireAuthorization(policy);

		_ = group.MapGet("/outbox", new RequestDelegate(OutboxCountsAsync));
		_ = group.MapGet("/outbox/parked", new RequestDelegate(ListParkedAsync));
		_ = group.MapPost("/outbox/parked/requeue", new RequestDelegate(RequeueAllParkedAsync));
		_ = group.MapPost("/outbox/parked/{eventId:guid}/requeue", new RequestDelegate(RequeueParkedAsync));
		_ = group.MapDelete("/outbox/parked", new RequestDelegate(PurgeParkedAsync));
		_ = group.MapGet("/inbox/suspended", new RequestDelegate(ListSuspendedAsync));
		_ = group.MapPost("/inbox/suspended/requeue", new RequestDelegate(RequeueAllSuspendedAsync));
		_ = group.MapPost("/inbox/suspended/{eventId:guid}/requeue", new RequestDelegate(RequeueSuspendedAsync));
		_ = group.MapDelete("/inbox/suspended", new RequestDelegate(PurgeSuspendedAsync));
		return group;
	}

	private static async Task OutboxCountsAsync(HttpContext context)
	{
		IOutboxStore outbox = context.RequestServices.GetRequiredService<IOutboxStore>();
		int maxAttempts = MaxAttempts(context);
		long pending = await outbox.CountPendingAsync(maxAttempts, context.RequestAborted).ConfigureAwait(false);
		long parked = await outbox.CountParkedAsync(maxAttempts, context.RequestAborted).ConfigureAwait(false);
		await WriteAsync(context, new OutboxCounts(pending, parked), EventOperationsJsonContext.Default.OutboxCounts).ConfigureAwait(false);
	}

	private static async Task ListParkedAsync(HttpContext context)
	{
		if (ReadPage(context, out int skip, out int take) is { } pageError)
		{
			await BadRequestAsync(context, pageError).ConfigureAwait(false);
			return;
		}

		IReadOnlyList<ParkedOutboxEvent> parked = await context.RequestServices.GetRequiredService<IOutboxStore>()
			.ListParkedAsync(skip, take, context.RequestAborted)
			.ConfigureAwait(false);
		await WriteAsync(context, parked, EventOperationsJsonContext.Default.IReadOnlyListParkedOutboxEvent).ConfigureAwait(false);
	}

	private static async Task RequeueParkedAsync(HttpContext context)
	{
		Guid eventId = Guid.Parse((string)context.Request.RouteValues["eventId"]!, CultureInfo.InvariantCulture);
		bool requeued = await context.RequestServices.GetRequiredService<IOutboxStore>()
			.RequeueAsync(eventId, context.RequestAborted)
			.ConfigureAwait(false);
		context.Response.StatusCode = requeued ? StatusCodes.Status204NoContent : StatusCodes.Status404NotFound;
	}

	private static async Task RequeueAllParkedAsync(HttpContext context)
	{
		int count = await context.RequestServices.GetRequiredService<IOutboxStore>()
			.RequeueAllParkedAsync(context.RequestAborted)
			.ConfigureAwait(false);
		await WriteAsync(context, new OperationCount(count), EventOperationsJsonContext.Default.OperationCount).ConfigureAwait(false);
	}

	private static async Task PurgeParkedAsync(HttpContext context)
	{
		if (ReadOlderThan(context, out DateTimeOffset olderThan) is { } dateError)
		{
			await BadRequestAsync(context, dateError).ConfigureAwait(false);
			return;
		}

		int count = await context.RequestServices.GetRequiredService<IOutboxStore>()
			.PurgeParkedAsync(olderThan, context.RequestAborted)
			.ConfigureAwait(false);
		await WriteAsync(context, new OperationCount(count), EventOperationsJsonContext.Default.OperationCount).ConfigureAwait(false);
	}

	private static async Task ListSuspendedAsync(HttpContext context)
	{
		if (ReadPage(context, out int skip, out int take) is { } pageError)
		{
			await BadRequestAsync(context, pageError).ConfigureAwait(false);
			return;
		}

		IReadOnlyList<SuspendedInboxEvent> suspended = await context.RequestServices.GetRequiredService<IInboxStore>()
			.ListSuspendedAsync(Consumer(context), skip, take, context.RequestAborted)
			.ConfigureAwait(false);
		await WriteAsync(context, suspended, EventOperationsJsonContext.Default.IReadOnlyListSuspendedInboxEvent).ConfigureAwait(false);
	}

	private static async Task RequeueSuspendedAsync(HttpContext context)
	{
		if (Consumer(context) is not { } consumer)
		{
			await BadRequestAsync(context, "The query parameter 'consumer' is required.").ConfigureAwait(false);
			return;
		}

		Guid eventId = Guid.Parse((string)context.Request.RouteValues["eventId"]!, CultureInfo.InvariantCulture);
		bool requeued = await context.RequestServices.GetRequiredService<IInboxStore>()
			.RequeueAsync(eventId, consumer, context.RequestAborted)
			.ConfigureAwait(false);
		context.Response.StatusCode = requeued ? StatusCodes.Status204NoContent : StatusCodes.Status404NotFound;
	}

	private static async Task RequeueAllSuspendedAsync(HttpContext context)
	{
		int count = await context.RequestServices.GetRequiredService<IInboxStore>()
			.RequeueAllSuspendedAsync(Consumer(context), context.RequestAborted)
			.ConfigureAwait(false);
		await WriteAsync(context, new OperationCount(count), EventOperationsJsonContext.Default.OperationCount).ConfigureAwait(false);
	}

	private static async Task PurgeSuspendedAsync(HttpContext context)
	{
		if (ReadOlderThan(context, out DateTimeOffset olderThan) is { } dateError)
		{
			await BadRequestAsync(context, dateError).ConfigureAwait(false);
			return;
		}

		int count = await context.RequestServices.GetRequiredService<IInboxStore>()
			.PurgeSuspendedAsync(olderThan, Consumer(context), context.RequestAborted)
			.ConfigureAwait(false);
		await WriteAsync(context, new OperationCount(count), EventOperationsJsonContext.Default.OperationCount).ConfigureAwait(false);
	}

	private static int MaxAttempts(HttpContext context) =>
		(int)Math.Min(int.MaxValue, context.RequestServices.GetService<IOptionsMonitor<SchedulerOptions>>()?.CurrentValue.MaxSchedulerRetries ?? new SchedulerOptions().MaxSchedulerRetries);

	private static string? Consumer(HttpContext context) =>
		context.Request.Query["consumer"].ToString() is { Length: > 0 } consumer ? consumer : null;

	/// <summary>Reads <c>skip</c> (0 by default) and <c>take</c> (50 by default, 1 to 1000).</summary>
	/// <returns>The error, or <see langword="null"/>.</returns>
	internal static string? ReadPage(HttpContext context, out int skip, out int take)
	{
		skip = 0;
		take = 50;
		string? skipText = context.Request.Query["skip"];
		string? takeText = context.Request.Query["take"];
		return (skipText is not null && (!int.TryParse(skipText, NumberStyles.None, CultureInfo.InvariantCulture, out skip) || skip < 0))
			|| (takeText is not null && (!int.TryParse(takeText, NumberStyles.None, CultureInfo.InvariantCulture, out take) || take is < 1 or > 1000))
			? "'skip' must be 0 or more, and 'take' 1 to 1000."
			: null;
	}

	/// <summary>Reads the required <c>olderThan</c> (ISO 8601).</summary>
	/// <returns>The error, or <see langword="null"/>.</returns>
	internal static string? ReadOlderThan(HttpContext context, out DateTimeOffset olderThan) =>
		DateTimeOffset.TryParse(context.Request.Query["olderThan"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out olderThan)
			? null
			: "The query parameter 'olderThan' (an ISO 8601 date) is required.";

	internal static Task BadRequestAsync(HttpContext context, string detail)
	{
		context.Response.StatusCode = StatusCodes.Status400BadRequest;
		return context.Response.WriteAsJsonAsync(
			new OperationError("Bad request", detail), EventOperationsJsonContext.Default.OperationError, "application/problem+json", context.RequestAborted);
	}

	internal static Task WriteAsync<T>(HttpContext context, T value, JsonTypeInfo<T> typeInfo) =>
		context.Response.WriteAsJsonAsync(value, typeInfo, contentType: null, context.RequestAborted);
}

/// <summary>The outbox's counts.</summary>
/// <param name="Pending">Events waiting for delivery.</param>
/// <param name="Parked">Events parked after their last failed attempt.</param>
public sealed record OutboxCounts(long Pending, long Parked);

/// <summary>The number of rows an operation changed.</summary>
/// <param name="Count">The rows.</param>
public sealed record OperationCount(int Count);

/// <summary>A problem detail of an operations endpoint.</summary>
/// <param name="Title">The title.</param>
/// <param name="Detail">The detail.</param>
public sealed record OperationError(string Title, string Detail);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(OutboxCounts))]
[JsonSerializable(typeof(OperationCount))]
[JsonSerializable(typeof(OperationError))]
[JsonSerializable(typeof(IReadOnlyList<ParkedOutboxEvent>))]
[JsonSerializable(typeof(IReadOnlyList<SuspendedInboxEvent>))]
internal sealed partial class EventOperationsJsonContext : JsonSerializerContext;
