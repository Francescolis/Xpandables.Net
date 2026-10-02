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
using System.Runtime.CompilerServices;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Sources that record how an operator drives them, for the <c>Aligned_*</c> tests that pin the
/// BCL-aligned behaviour of the paged LINQ operators.
/// </summary>
internal static class AlignedOperatorTestKit
{
	/// <summary>
	/// Returns a sequence over <paramref name="items"/> that appends <c>"{name}.start"</c> to
	/// <paramref name="log"/> on its first <c>MoveNextAsync</c>, <c>"{name}.next"</c> before each element,
	/// <c>"{name}.end"</c> after the last one and <c>"{name}.dispose"</c> when its enumerator is disposed.
	/// </summary>
	internal static async IAsyncEnumerable<T> Traced<T>(
		List<string> log,
		string name,
		IEnumerable<T> items,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		log.Add(name + ".start");
		try
		{
			foreach (T item in items)
			{
				cancellationToken.ThrowIfCancellationRequested();
				log.Add(name + ".next");
				yield return item;
			}

			log.Add(name + ".end");
		}
		finally
		{
			log.Add(name + ".dispose");
		}
	}

	/// <summary>A traced sequence exposed as a paged sequence (<see cref="PaginationStrategy.Manual"/>).</summary>
	internal static IAsyncPagedEnumerable<T> TracedPaged<T>(List<string> log, string name, params T[] items) =>
		Traced(log, name, items).ToAsyncPagedEnumerable();

	/// <summary>An untraced paged sequence over <paramref name="items"/>.</summary>
	internal static IAsyncPagedEnumerable<T> Paged<T>(params T[] items) =>
		items.ToAsyncEnumerable().ToAsyncPagedEnumerable();

	/// <summary>Counts the entries of <paramref name="log"/> equal to <paramref name="entry"/>.</summary>
	internal static int Occurrences(this List<string> log, string entry) =>
		log.Count(e => e == entry);
}
