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
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Results;

namespace System.Handlers;

/// <summary>
/// The traces and metrics of Xpandables.Handlers: one internal span <c>handle {RequestName}</c> and one
/// <c>xpandables.handlers.duration</c> measurement per request the mediator sends. Nothing is created or recorded unless
/// a listener asks; a listener that throws is traced and ignored.
/// </summary>
internal static class HandlersTelemetry
{
	internal const string Name = "Xpandables.Handlers";

	private const string RequestNameTag = "xpandables.request.name";

	private static readonly string? _version = typeof(HandlersTelemetry).Assembly.GetName().Version?.ToString();

	internal static readonly ActivitySource Source = new(Name, _version);

	internal static readonly Meter Meter = new(Name, _version);

	internal static readonly Histogram<double> Duration = Meter.CreateHistogram<double>(
		"xpandables.handlers.duration", unit: "s", description: "Duration of the requests the mediator sends.");

	/// <summary>Whether the span or the histogram has a listener: a request is observed only then. A listener attached
	/// while a request is starting may miss that one request.</summary>
	internal static bool IsObserved => Source.HasListeners() || Duration.Enabled;

	/// <summary>The request name and the span name of <typeparamref name="TRequest"/>, built once.</summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	internal static class Names<TRequest>
	{
		internal static readonly string Request = typeof(TRequest).Name;

		internal static readonly string Span = "handle " + Request;
	}

	/// <summary>Starts the span of a request, or returns <see langword="null"/> when nothing listens to it.</summary>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "A telemetry listener must not change the request's outcome.")]
	internal static Activity? Start(string spanName, string requestName)
	{
		if (!Source.HasListeners())
		{
			return null;
		}

		try
		{
			Activity? activity = Source.StartActivity(spanName, ActivityKind.Internal);
			activity?.SetTag(RequestNameTag, requestName);
			return activity;
		}
		catch (Exception exception)
		{
			Trace.TraceWarning($"A telemetry listener of {Name} failed when a request started: {exception}");
			return null;
		}
	}

	/// <summary>Ends a request that completed without a response.</summary>
	internal static void Succeeded(Activity? activity, string requestName, long startTimestamp) =>
		End(activity, requestName, startTimestamp, errorType: null, exception: null);

	/// <summary>Ends a request that returned <paramref name="response"/>: a failed <see cref="Result"/> is an error whose
	/// type is its status code.</summary>
	internal static void Completed<TResponse>(Activity? activity, string requestName, long startTimestamp, TResponse response) =>
		End(activity, requestName, startTimestamp,
			response is Result { IsFailure: true } failure ? ((int)failure.StatusCode).ToString(CultureInfo.InvariantCulture) : null,
			exception: null);

	/// <summary>Ends a request that threw <paramref name="exception"/>.</summary>
	internal static void Failed(Activity? activity, string requestName, long startTimestamp, Exception exception) =>
		End(activity, requestName, startTimestamp, exception.GetType().FullName, exception);

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "A telemetry listener must not change the request's outcome.")]
	private static void End(Activity? activity, string requestName, long startTimestamp, string? errorType, Exception? exception)
	{
		// The histogram first, then the span: a listener failing on either does not skip the other.
		try
		{
			if (Duration.Enabled)
			{
				var tags = new TagList { { RequestNameTag, requestName } };
				if (errorType is not null)
				{
					tags.Add("error.type", errorType);
				}

				Duration.Record(Stopwatch.GetElapsedTime(startTimestamp).TotalSeconds, tags);
			}
		}
		catch (Exception failure)
		{
			Trace.TraceWarning($"A telemetry listener of {Name} failed when a request's duration was recorded: {failure}");
		}

		try
		{
			if (activity is not null)
			{
				if (errorType is not null)
				{
					activity.SetStatus(ActivityStatusCode.Error, errorType);
					activity.SetTag("error.type", errorType);
					if (exception is not null)
					{
						activity.AddException(exception);
					}
				}

				activity.Dispose();
			}
		}
		catch (Exception failure)
		{
			Trace.TraceWarning($"A telemetry listener of {Name} failed when a request ended: {failure}");
		}
	}
}
