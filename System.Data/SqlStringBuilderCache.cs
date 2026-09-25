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
using System.Text;

namespace System.Data;

/// <summary>
/// One <see cref="StringBuilder"/> per thread for the SQL builders: a statement is written into the same buffer
/// every time instead of a new one whose chunks grow with it. A statement built while another is (a subquery)
/// gets its own.
/// </summary>
internal static class SqlStringBuilderCache
{
	// Larger buffers are not kept: one unusual statement would otherwise pin its buffer for the thread's lifetime.
	private const int MaxCapacity = 8 * 1024;

	[ThreadStatic]
	private static StringBuilder? _cached;

	public static StringBuilder Acquire()
	{
		StringBuilder? builder = _cached;
		if (builder is null)
		{
			return new StringBuilder(256);
		}

		_cached = null;
		builder.Clear();
		return builder;
	}

	public static string GetStringAndRelease(StringBuilder builder)
	{
		string text = builder.ToString();
		if (builder.Capacity <= MaxCapacity)
		{
			_cached = builder;
		}

		return text;
	}
}
