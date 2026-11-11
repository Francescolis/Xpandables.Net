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
namespace Microsoft.AspNetCore;

/// <summary>
/// Represents configuration options for event context propagation, including header names for correlation and causation
/// identifiers.
/// </summary>
/// <remarks>Use this type to specify the HTTP header names used to carry correlation and causation IDs when
/// propagating event context across service boundaries. These options are typically used in distributed systems to
/// enable end-to-end tracing and diagnostics.</remarks>
public sealed record EventContextOptions
{
	/// <summary>
	/// Gets or sets the name of the HTTP header that carries the correlation identifier. The default value is
	/// <c>X-Correlation-Id</c>.
	/// </summary>
	/// <remarks><c>traceparent</c> is refused: it carries the W3C trace context, which is the trace's, never a correlation
	/// identifier.</remarks>
	/// <exception cref="ArgumentException">The value is <see langword="null"/>, white space or <c>traceparent</c>.</exception>
	public string CorrelationIdHeaderName
	{
		get;
		set
		{
			ArgumentException.ThrowIfNullOrWhiteSpace(value);
			field = string.Equals(value, TraceParentHeaderName, StringComparison.OrdinalIgnoreCase)
				? throw new ArgumentException("The traceparent header carries the trace context, not a correlation identifier.", nameof(value))
				: value;
		}
	} = "X-Correlation-Id";

	private const string TraceParentHeaderName = "traceparent";

	/// <summary>
	/// Gets or sets the name of the HTTP header used to carry the causation identifier for distributed tracing or correlation
	/// purposes. The default value is "X-Causation-Id".
	/// </summary>
	public string CausationIdHeaderName { get; set; } = "X-Causation-Id";
}
