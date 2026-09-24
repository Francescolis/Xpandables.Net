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
namespace System.Events;

/// <summary>
/// Publishes events using multiple underlying <see cref="IEventPublisher"/> implementations.
/// </summary>
/// <remarks>
/// <para>This is useful when you want to publish the same event to multiple targets (e.g. in-process handlers + external bus).</para>
/// <para>The publishers run one after another, and each runs even when another fails; every failure is reported
/// (a single one as thrown, several as an <see cref="AggregateException"/>). They were started together: a
/// publisher throwing synchronously left those already started unobserved, and <c>Task.WhenAll</c> reported only
/// the first failure.</para>
/// </remarks>
public sealed class CompositeEventPublisher(IEnumerable<IEventPublisher> publishers) : IEventPublisher
{
    private readonly IEventPublisher[] _publishers = [.. (publishers ?? throw new ArgumentNullException(nameof(publishers)))
        .Where(static p => p is not CompositeEventPublisher)];

    /// <inheritdoc/>
    public async Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
        where TEvent : class, IEvent
    {
        ArgumentNullException.ThrowIfNull(@event);

        List<Exception>? failures = null;

        foreach (IEventPublisher publisher in _publishers)
        {
            failures = await EventDispatch
                .InvokeAsync(static (state, token) => state.publisher.PublishAsync(state.@event, token), (publisher, @event), failures, cancellationToken)
                .ConfigureAwait(false);
        }

        EventDispatch.ThrowIfAny(failures);
    }
}
