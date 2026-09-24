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

namespace System.Events;

/// <summary>
/// Collects the failures of the handlers of one event, so that every handler runs and every failure is
/// reported.
/// </summary>
/// <remarks>
/// Handlers used to be started together and awaited with <c>Task.WhenAll</c>, which rethrows only the
/// first exception; or run in turn, where the first failure kept the others from running at all. A caller
/// then saw one failure among several — a deferral could hide a genuine error.
/// </remarks>
internal static class EventDispatch
{
	/// <summary>
	/// Records <paramref name="exception"/>, flattening an <see cref="AggregateException"/>.
	/// </summary>
	/// <returns>The list of failures, created on the first one.</returns>
	public static List<Exception> Record(List<Exception>? failures, Exception exception)
	{
		failures ??= [];

		if (exception is AggregateException aggregate)
		{
			failures.AddRange(aggregate.Flatten().InnerExceptions);
		}
		else
		{
			failures.Add(exception);
		}

		return failures;
	}

	/// <summary>
	/// Throws the recorded failures: a single one as it was thrown, several as an
	/// <see cref="AggregateException"/>.
	/// </summary>
	public static void ThrowIfAny(List<Exception>? failures)
	{
		if (failures is null or { Count: 0 })
		{
			return;
		}

		if (failures.Count == 1)
		{
			ExceptionDispatchInfo.Throw(failures[0]);
		}

		throw new AggregateException("Several handlers failed to process the event.", failures);
	}

	/// <summary>
	/// Runs one handler, recording its failure. Cancellation of the dispatch itself stops it at once.
	/// </summary>
	/// <returns>The list of failures, created on the first one.</returns>
	public static async Task<List<Exception>?> InvokeAsync<TArgument>(
		Func<TArgument, CancellationToken, Task> handler,
		TArgument argument,
		List<Exception>? failures,
		CancellationToken cancellationToken)
	{
		try
		{
			await handler(argument, cancellationToken).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			throw;
		}
#pragma warning disable CA1031 // Every failure is reported once all handlers have run.
		catch (Exception exception)
#pragma warning restore CA1031
		{
			failures = Record(failures, exception);
		}

		return failures;
	}
}
