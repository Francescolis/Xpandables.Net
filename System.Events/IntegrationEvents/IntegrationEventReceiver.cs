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
using System.Runtime.ExceptionServices;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.IntegrationEvents;

/// <summary>
/// The library's <see cref="IIntegrationEventReceiver"/>: it reads the event with the <see cref="EventSerializer"/>, which
/// resolves the name (or an alias) through the <see cref="EventTypeRegistry"/> and runs the upcasters of an older version,
/// then runs the consumers in one scope: the ambient request scope when there is one, else a scope of its own.
/// </summary>
/// <param name="registry">The registry of the consumers.</param>
/// <param name="serializer">The serializer of the events (registered by <c>AddXEventConverters()</c>), which reads the
/// UTF-8 payload.</param>
/// <param name="scopeFactory">Creates the scope of a delivery made without an ambient scope.</param>
public sealed class IntegrationEventReceiver(
	IEventConsumerRegistry registry,
	EventSerializer serializer,
	IServiceScopeFactory scopeFactory) : IIntegrationEventReceiver
{
	private readonly IEventConsumerRegistry _registry = registry ?? throw new ArgumentNullException(nameof(registry));
	private readonly EventSerializer _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
	private readonly IServiceScopeFactory _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));

	/// <inheritdoc />
	public async Task ReceiveAsync(IntegrationEventEnvelope envelope, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(envelope);

		// The consumers see the envelope (their spans continue its trace) and run under the event's correlation, the event
		// as the cause; both end when this method returns.
		EventScopes.FlowDelivery(envelope);
		using IDisposable correlation = EventScopes.Correlation(envelope.CorrelationId, envelope.EventId);

		// The payload is read as UTF-8 bytes: no string is made of it. A name that resolves to another kind of event is the
		// sender's error, reported with the envelope's name and id like any failure of the delivery.
		if (_serializer.Deserialize(envelope.EventName, envelope.EventVersion, envelope.Payload.Span) is not IIntegrationEvent @event)
		{
			throw new InvalidOperationException(
				$"The event {envelope.EventId} named '{envelope.EventName}' (version {envelope.EventVersion}) is not an integration event.");
		}

		IReadOnlyList<IEventConsumerWrapper> wrappers = _registry.GetWrappers(@event.GetType());
		if (wrappers.Count == 0)
		{
			return;
		}

		List<Exception> failures;
		if (RequestScopeAccessor.Current is not null)
		{
			failures = await ConsumeAsync(wrappers, @event, cancellationToken).ConfigureAwait(false);
		}
		else
		{
			AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
			await using (scope.ConfigureAwait(false))
			{
				using (RequestScopeAccessor.BeginScope(scope.ServiceProvider))
				{
					failures = await ConsumeAsync(wrappers, @event, cancellationToken).ConfigureAwait(false);
				}
			}
		}

		ThrowIfFailed(failures);
	}

	private static async Task<List<Exception>> ConsumeAsync(
		IReadOnlyList<IEventConsumerWrapper> wrappers,
		IIntegrationEvent @event,
		CancellationToken cancellationToken)
	{
		var failures = new List<Exception>();
		foreach (IEventConsumerWrapper wrapper in wrappers)
		{
			failures.AddRange(await wrapper.ConsumeEachAsync(@event, cancellationToken).ConfigureAwait(false));
		}

		return failures;
	}

	// One failure is rethrown as it is; deferrals alone are the deferral with the latest retry time; anything else is an
	// AggregateException of every failure.
	private static void ThrowIfFailed(List<Exception> failures)
	{
		if (failures.Count == 0)
		{
			return;
		}

		if (failures.Count == 1)
		{
			ExceptionDispatchInfo.Throw(failures[0]);
		}

		if (failures.TrueForAll(static failure => failure is InboxEventDeferredException))
		{
			ExceptionDispatchInfo.Throw(failures
				.Cast<InboxEventDeferredException>()
				.MaxBy(static deferred => deferred.RetryAfter ?? DateTime.MinValue)!);
		}

		throw new AggregateException("Several consumers of the integration event failed.", failures);
	}
}
