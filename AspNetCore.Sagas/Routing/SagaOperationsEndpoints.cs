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
using System.Globalization;
using System.Sagas;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Routing;

/// <summary>
/// Maps the operations endpoints of Xpandables.Sagas. Every endpoint requires the given authorization policy; cancel and
/// retry record the operator (the user's name) in the saga's history. The handlers are plain <see cref="RequestDelegate"/>s
/// writing source-generated JSON: Native AOT compatible.
/// </summary>
public static class SagaOperationsEndpoints
{
	/// <summary>
	/// Maps, under <paramref name="prefix"/>:
	/// <list type="bullet">
	/// <item><c>GET ?name=&amp;status=&amp;deadlineBefore=&amp;skip=&amp;take=</c>: the instances, newest first;</item>
	/// <item><c>GET counts?name=</c>: the instances by status;</item>
	/// <item><c>GET definitions</c>, <c>GET definitions/{name}/{version}/diagram</c> (a Mermaid state diagram);</item>
	/// <item><c>GET {sagaId}</c>, <c>GET {sagaId}/history</c>;</item>
	/// <item><c>POST {sagaId}/cancel</c> (body <c>{"reason": "…"}</c>) and <c>POST {sagaId}/retry</c>: 202 once the request is
	/// enqueued to the saga, 404 for an unknown instance. Asking twice changes nothing more: the saga ignores a cancellation
	/// when it no longer runs, and a retry when it has not failed.</item>
	/// </list>
	/// </summary>
	/// <param name="endpoints">The route builder.</param>
	/// <param name="policy">The authorization policy every endpoint requires: no anonymous operations endpoint can be mapped.</param>
	/// <param name="prefix">The route prefix (<c>/_ops/sagas</c> by default).</param>
	/// <returns>The group, for more conventions.</returns>
	/// <exception cref="ArgumentException"><paramref name="policy"/> is null or whitespace.</exception>
	public static RouteGroupBuilder MapXSagaOperations(this IEndpointRouteBuilder endpoints, string policy, string prefix = "/_ops/sagas")
	{
		ArgumentNullException.ThrowIfNull(endpoints);
		ArgumentException.ThrowIfNullOrWhiteSpace(policy);
		ArgumentException.ThrowIfNullOrWhiteSpace(prefix);

		RouteGroupBuilder group = endpoints.MapGroup(prefix);
		_ = group.RequireAuthorization(policy);

		_ = group.MapGet("/", new RequestDelegate(ListAsync));
		_ = group.MapGet("/counts", new RequestDelegate(CountsAsync));
		_ = group.MapGet("/definitions", new RequestDelegate(DefinitionsAsync));
		_ = group.MapGet("/definitions/{name}/{version:int}/diagram", new RequestDelegate(DiagramAsync));
		_ = group.MapGet("/{sagaId:guid}", new RequestDelegate(GetAsync));
		_ = group.MapGet("/{sagaId:guid}/history", new RequestDelegate(HistoryAsync));
		_ = group.MapPost("/{sagaId:guid}/cancel", new RequestDelegate(CancelAsync));
		_ = group.MapPost("/{sagaId:guid}/retry", new RequestDelegate(RetryAsync));
		return group;
	}

	private static async Task ListAsync(HttpContext context)
	{
		if (EventOperationsEndpoints.ReadPage(context, out int skip, out int take) is { } pageError)
		{
			await EventOperationsEndpoints.BadRequestAsync(context, pageError).ConfigureAwait(false);
			return;
		}

		SagaStatus? status = null;
		if (context.Request.Query["status"].ToString() is { Length: > 0 } statusText)
		{
			if (!Enum.TryParse(statusText, ignoreCase: true, out SagaStatus parsed))
			{
				await EventOperationsEndpoints.BadRequestAsync(context, $"Unknown status '{statusText}'.").ConfigureAwait(false);
				return;
			}

			status = parsed;
		}

		DateTimeOffset? deadlineBefore = null;
		if (context.Request.Query["deadlineBefore"].ToString() is { Length: > 0 } deadlineText)
		{
			if (!DateTimeOffset.TryParse(deadlineText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset parsed))
			{
				await EventOperationsEndpoints.BadRequestAsync(context, "'deadlineBefore' must be an ISO 8601 date.").ConfigureAwait(false);
				return;
			}

			deadlineBefore = parsed;
		}

		var query = new SagaQuery
		{
			Name = Name(context),
			Status = status,
			DeadlineBefore = deadlineBefore,
			Skip = skip,
			Take = take,
		};
		var instances = new List<SagaInstance>();
		await foreach (SagaInstance instance in context.RequestServices.GetRequiredService<ISagaStore>()
			.QueryAsync(query, context.RequestAborted)
			.ConfigureAwait(false))
		{
			instances.Add(instance);
		}

		await EventOperationsEndpoints.WriteAsync(context, instances, SagaOperationsJsonContext.Default.ListSagaInstance).ConfigureAwait(false);
	}

	private static async Task CountsAsync(HttpContext context)
	{
		IReadOnlyDictionary<SagaStatus, long> counts = await context.RequestServices.GetRequiredService<ISagaStore>()
			.CountByStatusAsync(Name(context), context.RequestAborted)
			.ConfigureAwait(false);
		Dictionary<string, long> byStatus = Enum.GetValues<SagaStatus>()
			.ToDictionary(status => status.ToString(), status => counts.TryGetValue(status, out long count) ? count : 0, StringComparer.Ordinal);
		await EventOperationsEndpoints.WriteAsync(context, byStatus, SagaOperationsJsonContext.Default.DictionaryStringInt64).ConfigureAwait(false);
	}

	private static Task DefinitionsAsync(HttpContext context)
	{
		List<SagaDefinitionInfo> definitions = [.. context.RequestServices.GetRequiredService<ISagaRegistry>().Definitions
			.OrderBy(definition => definition.Name, StringComparer.Ordinal)
			.ThenBy(definition => definition.Version)
			.Select(definition => new SagaDefinitionInfo(definition.Name, definition.Version, definition.States, definition.Steps, definition.Deadline))];
		return EventOperationsEndpoints.WriteAsync(context, definitions, SagaOperationsJsonContext.Default.ListSagaDefinitionInfo);
	}

	private static async Task DiagramAsync(HttpContext context)
	{
		string name = (string)context.Request.RouteValues["name"]!;
		int version = int.Parse((string)context.Request.RouteValues["version"]!, CultureInfo.InvariantCulture);
		if (!context.RequestServices.GetRequiredService<ISagaRegistry>().TryGet(name, version, out ISagaDefinition? definition))
		{
			context.Response.StatusCode = StatusCodes.Status404NotFound;
			return;
		}

		context.Response.ContentType = "text/plain; charset=utf-8";
		await context.Response.WriteAsync(definition.ToMermaid(), context.RequestAborted).ConfigureAwait(false);
	}

	private static async Task GetAsync(HttpContext context)
	{
		SagaInstance? instance = await context.RequestServices.GetRequiredService<ISagaManager>()
			.GetAsync(SagaId(context), context.RequestAborted)
			.ConfigureAwait(false);
		if (instance is null)
		{
			context.Response.StatusCode = StatusCodes.Status404NotFound;
			return;
		}

		await EventOperationsEndpoints.WriteAsync(context, instance, SagaOperationsJsonContext.Default.SagaInstance).ConfigureAwait(false);
	}

	private static async Task HistoryAsync(HttpContext context)
	{
		Guid sagaId = SagaId(context);
		if (await context.RequestServices.GetRequiredService<ISagaManager>().GetAsync(sagaId, context.RequestAborted).ConfigureAwait(false) is null)
		{
			context.Response.StatusCode = StatusCodes.Status404NotFound;
			return;
		}

		IReadOnlyList<SagaHistoryRecord> history = await context.RequestServices.GetRequiredService<ISagaAuditStore>()
			.ReadAsync(sagaId, context.RequestAborted)
			.ConfigureAwait(false);
		await EventOperationsEndpoints.WriteAsync(context, history, SagaOperationsJsonContext.Default.IReadOnlyListSagaHistoryRecord).ConfigureAwait(false);
	}

	private static async Task CancelAsync(HttpContext context)
	{
		SagaCancelRequest? request;
		try
		{
			request = await context.Request.ReadFromJsonAsync(SagaOperationsJsonContext.Default.SagaCancelRequest, context.RequestAborted).ConfigureAwait(false);
		}
		catch (Exception exception) when (exception is JsonException or InvalidOperationException)
		{
			request = null;
		}

		if (request is null || string.IsNullOrWhiteSpace(request.Reason))
		{
			await EventOperationsEndpoints.BadRequestAsync(context, "The body must be {\"reason\": \"…\"}.").ConfigureAwait(false);
			return;
		}

		bool found = await context.RequestServices.GetRequiredService<ISagaManager>()
			.CancelAsync(SagaId(context), request.Reason, Operator(context), context.RequestAborted)
			.ConfigureAwait(false);
		context.Response.StatusCode = found ? StatusCodes.Status202Accepted : StatusCodes.Status404NotFound;
	}

	private static async Task RetryAsync(HttpContext context)
	{
		bool found = await context.RequestServices.GetRequiredService<ISagaManager>()
			.RetryAsync(SagaId(context), Operator(context), context.RequestAborted)
			.ConfigureAwait(false);
		context.Response.StatusCode = found ? StatusCodes.Status202Accepted : StatusCodes.Status404NotFound;
	}

	private static Guid SagaId(HttpContext context) =>
		Guid.Parse((string)context.Request.RouteValues["sagaId"]!, CultureInfo.InvariantCulture);

	private static string? Name(HttpContext context) =>
		context.Request.Query["name"].ToString() is { Length: > 0 } name ? name : null;

	private static string? Operator(HttpContext context) => context.User.Identity?.Name;
}

/// <summary>A registered saga definition, as the operations endpoints list it.</summary>
/// <param name="Name">The saga's name.</param>
/// <param name="Version">The definition's version.</param>
/// <param name="States">The states.</param>
/// <param name="Steps">The steps.</param>
/// <param name="Deadline">The deadline from the start.</param>
public sealed record SagaDefinitionInfo(string Name, int Version, IReadOnlyList<string> States, IReadOnlyList<string> Steps, TimeSpan? Deadline);

/// <summary>The body of a cancellation request.</summary>
/// <param name="Reason">The reason, recorded in the history.</param>
public sealed record SagaCancelRequest(string Reason);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(SagaInstance))]
[JsonSerializable(typeof(List<SagaInstance>))]
[JsonSerializable(typeof(IReadOnlyList<SagaHistoryRecord>))]
[JsonSerializable(typeof(List<SagaDefinitionInfo>))]
[JsonSerializable(typeof(Dictionary<string, long>))]
[JsonSerializable(typeof(SagaCancelRequest))]
internal sealed partial class SagaOperationsJsonContext : JsonSerializerContext;
