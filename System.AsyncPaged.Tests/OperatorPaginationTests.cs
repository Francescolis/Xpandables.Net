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
namespace System.AsyncPaged.Tests;

/// <summary>
/// Which operators keep the source's total and continuation token (spec D5): a projection keeps both (its items are the
/// source's, one for one, in order); an operator that changes the count or the order of the items keeps the page size
/// and the current page only.
/// </summary>
public sealed class OperatorPaginationTests
{
	private static readonly Pagination s_source = Pagination.Create(pageSize: 6, currentPage: 2, continuationToken: "next", totalCount: 60);
	private static readonly Pagination s_reshaped = Pagination.Create(pageSize: 6, currentPage: 2);

	public static TheoryData<string> Projections => ["Select", "SelectAsync", "SelectIndexed", "Cast", "Index", "Scan", "GroupJoin"];

	public static TheoryData<string> Reshapers =>
	[
		"Where", "Take", "Skip", "TakeLast", "Distinct", "OrderBy", "OrderByThenBy", "Reverse", "Join", "GroupBy", "Chunk",
		"Concat", "Append", "Union", "Zip", "SelectMany", "Window", "Pairwise", "ScanSeed",
	];

	[Theory]
	[MemberData(nameof(Projections))]
	public async Task Projection_KeepsTheTotalAndTheToken(string name) =>
		Assert.Equal(s_source, await PaginationOf(name));

	[Theory]
	[MemberData(nameof(Reshapers))]
	public async Task CountOrOrderChange_DropsTheTotalAndTheToken(string name) =>
		Assert.Equal(s_reshaped, await PaginationOf(name));

	[Fact] // Skip(0) returns the source itself, pagination included
	public async Task SkipZero_IsTheSource()
	{
		IAsyncPagedEnumerable<int> source = Source();

		Assert.Same(source, source.Skip(0));
		Assert.Equal(s_source, await source.Skip(0).GetPaginationAsync());
	}

	[Fact] // the item-aware strategy counts what the operator yielded
	public async Task ItemAware_AfterAReshapingOperator_CountsTheItemsYielded()
	{
		await using IAsyncPagedEnumerator<int> enumerator = Source().Where(x => x > 2)
			.WithStrategy(PaginationStrategy.ItemAware)
			.GetAsyncEnumerator();

		while (await enumerator.MoveNextAsync())
		{
		}

		Assert.Equal(4, enumerator.Pagination.TotalCount);
	}

	private static IAsyncPagedEnumerable<int> Source() => AsyncEnumerable.Range(1, 6).ToAsyncPagedEnumerable(s_source);

	private static Task<Pagination> PaginationOf(string name) => name switch
	{
		"Select" => Source().Select(x => x + 1).GetPaginationAsync(),
		"SelectAsync" => Source().Select((int x, CancellationToken _) => ValueTask.FromResult(x + 1)).GetPaginationAsync(),
		"SelectIndexed" => Source().Select((x, i) => x + i).GetPaginationAsync(),
		"Cast" => Source().Select(x => (object)x).Cast<int>().GetPaginationAsync(),
		"Index" => Source().Index().GetPaginationAsync(),
		"Scan" => Source().Scan((a, b) => a + b).GetPaginationAsync(),
		"GroupJoin" => Source().GroupJoin(AsyncEnumerable.Range(1, 3), x => x, y => y, (x, ys) => x).GetPaginationAsync(),
		"Where" => Source().Where(x => x > 2).GetPaginationAsync(),
		"Take" => Source().Take(2).GetPaginationAsync(),
		"Skip" => Source().Skip(2).GetPaginationAsync(),
		"TakeLast" => Source().TakeLast(2).GetPaginationAsync(),
		"Distinct" => Source().Distinct().GetPaginationAsync(),
		"OrderBy" => Source().OrderBy(x => -x).GetPaginationAsync(),
		"OrderByThenBy" => Source().OrderBy(x => x % 2).ThenBy(x => x).GetPaginationAsync(),
		"Reverse" => Source().Reverse().GetPaginationAsync(),
		"Join" => Source().Join(AsyncEnumerable.Range(1, 3), x => x, y => y, (x, y) => x + y).GetPaginationAsync(),
		"GroupBy" => Source().GroupBy(x => x % 2).GetPaginationAsync(),
		"Chunk" => Source().Chunk(2).GetPaginationAsync(),
		"Concat" => Source().Concat(AsyncEnumerable.Range(7, 2)).GetPaginationAsync(),
		"Append" => Source().Append(7).GetPaginationAsync(),
		"Union" => Source().Union(AsyncEnumerable.Range(4, 6)).GetPaginationAsync(),
		"Zip" => Source().Zip(AsyncEnumerable.Range(1, 3)).GetPaginationAsync(),
		"SelectMany" => Source().SelectMany((int x, CancellationToken _) => ValueTask.FromResult<IEnumerable<int>>([x, x])).GetPaginationAsync(),
		"Window" => Source().Window(2).GetPaginationAsync(),
		"Pairwise" => Source().Pairwise().GetPaginationAsync(),
		"ScanSeed" => Source().Scan(0, (a, b) => a + b).GetPaginationAsync(),
		_ => throw new ArgumentOutOfRangeException(nameof(name), name, null)
	};
}
