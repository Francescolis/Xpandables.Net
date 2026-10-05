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

namespace System.Data.Tests;

/// <summary>
/// What a translation remembers lives as long as its statement: an expression, and what it captured, are not held once
/// the SQL is built, nor after a translation that failed.
/// </summary>
public sealed class TranslationStateTests
{
	private sealed class Holder
	{
		public int Value { get; init; }
	}

	[Fact]
	public void A_captured_value_is_not_held_after_its_statement()
	{
		WeakReference captured = Translate(new MsDataSqlBuilder(), fail: false);

		GC.Collect();
		GC.WaitForPendingFinalizers();
		GC.Collect();

		Assert.False(captured.IsAlive);
	}

	[Fact]
	public void A_captured_value_is_not_held_after_a_failed_translation()
	{
		WeakReference captured = Translate(new MsDataSqlBuilder(), fail: true);

		GC.Collect();
		GC.WaitForPendingFinalizers();
		GC.Collect();

		Assert.False(captured.IsAlive);
	}

	[Fact]
	public void A_captured_value_is_not_held_after_a_failed_translation_once_another_statement_is_built()
	{
		var builder = new MsDataSqlBuilder();
		WeakReference captured = Translate(builder, fail: true);
		_ = builder.BuildSelect(DataQuery.For<RowItem>().Where(i => i.Count == 1).Build());

		GC.Collect();
		GC.WaitForPendingFinalizers();
		GC.Collect();

		Assert.False(captured.IsAlive);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static WeakReference Translate(MsDataSqlBuilder builder, bool fail)
	{
		var holder = new Holder { Value = 3 };
		if (fail)
		{
			// A method the translator does not know: the translation throws after visiting the comparison.
			_ = Assert.ThrowsAny<Exception>(() => builder.BuildSelect(
				DataQuery.For<RowItem>().Where(i => i.Count + holder.Value == Unknown(i.Count)).Build()));
		}
		else
		{
			_ = builder.BuildSelect(DataQuery.For<RowItem>().Where(i => i.Count + holder.Value > 1 && i.Count != holder.Value * 2).Build());
		}

		return new WeakReference(holder);
	}

	private static int Unknown(int value) => value;
}
