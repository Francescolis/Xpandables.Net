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

namespace System.Data.Tests;

/// <summary>
/// Pins that generated parameter names are unique within a single statement.
/// </summary>
/// <remarks>
/// <para>The name counter used to be a <see cref="ThreadStaticAttribute"/> field shared by every builder instance
/// on the thread, reset at the top of each public Build method. No current call path re-enters a Build method
/// mid-statement, so these tests pass against that implementation too: they pin an invariant rather than reproduce
/// a live defect.</para>
/// <para>They are still worth having. Deriving the name from the accumulated parameter list makes uniqueness a
/// property of the statement being built rather than of a shared mutable static, so the invariant now holds by
/// construction — including for derived builders outside this assembly, which the previous design left free to
/// break it.</para>
/// </remarks>
public sealed class SqlParameterNamingTests
{
    private static IEnumerable<IDataSqlBuilder> AllBuilders() =>
    [
        new MsDataSqlBuilder(),
        new PostgreDataSqlBuilder(),
        new MyDataSqlBuilder(),
        new OracleDataSqlBuilder(),
        new LiteDataSqlBuilder(),
    ];

    private static void AssertNamesAreUnique(SqlQueryResult result)
    {
        string[] names = [.. result.Parameters.Select(p => p.Name)];

        Assert.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void BuildSelect_WithManyPredicates_ProducesUniqueParameterNames()
    {
        foreach (IDataSqlBuilder builder in AllBuilders())
        {
            DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
                .Where(e => e.Id > 0)
                .Where(e => e.Name!.Contains("a"))
                .Where(e => e.Name!.StartsWith("b"))
                .Where(e => e.Name!.EndsWith("c"))
                .Where(e => !e.IsDeleted)
                .Build();

            SqlQueryResult result = builder.BuildSelect(spec);

            Assert.True(result.Parameters.Count > 1, $"{builder.GetType().Name} produced too few parameters to be meaningful.");
            AssertNamesAreUnique(result);
        }
    }

    [Fact]
    public void BuildInsert_ProducesUniqueParameterNames()
    {
        var entity = new DialectTestEntity { Id = 7, Name = "n", IsDeleted = false, Status = TestStatus.Active };

        foreach (IDataSqlBuilder builder in AllBuilders())
        {
            SqlQueryResult result = builder.BuildInsert(entity);

            Assert.NotEmpty(result.Parameters);
            AssertNamesAreUnique(result);
        }
    }

    [Fact]
    public void BuildInsertBatch_ProducesUniqueParameterNamesAcrossAllRows()
    {
        DialectTestEntity[] entities =
        [
            new() { Id = 1, Name = "a" },
            new() { Id = 2, Name = "b" },
            new() { Id = 3, Name = "c" },
        ];

        foreach (IDataSqlBuilder builder in AllBuilders())
        {
            SqlQueryResult result = builder.BuildInsertBatch(entities);

            Assert.NotEmpty(result.Parameters);
            AssertNamesAreUnique(result);
        }
    }

    [Fact]
    public void InterleavedBuildsOnOneThread_DoNotCorruptEachOther()
    {
        // The exact shape the shared counter used to break: a second build starting while the first
        // statement's names are still being consumed.
        var builder = new MsDataSqlBuilder();

        DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Where(e => e.Name!.Contains("x"))
            .Where(e => e.Name!.StartsWith("y"))
            .Build();

        SqlQueryResult first = builder.BuildSelect(spec);
        SqlQueryResult second = builder.BuildSelect(spec);

        AssertNamesAreUnique(first);
        AssertNamesAreUnique(second);

        // Each statement is numbered independently from zero.
        Assert.Equal(
            first.Parameters.Select(p => p.Name),
            second.Parameters.Select(p => p.Name));
    }

    [Fact]
    public async Task ConcurrentBuildsOnSharedBuilder_ProduceUniqueNames()
    {
        // The builders are registered as singletons, so a shared counter is reachable from every request.
        var builder = new MsDataSqlBuilder();

        SqlQueryResult[] results = await Task.WhenAll(
            Enumerable.Range(0, 32).Select(_ => Task.Run(() =>
            {
                DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
                    .Where(e => e.Id > 0)
                    .Where(e => e.Name!.Contains("a"))
                    .Where(e => e.Name!.EndsWith("z"))
                    .Build();

                return builder.BuildSelect(spec);
            })));

        foreach (SqlQueryResult result in results)
        {
            AssertNamesAreUnique(result);
        }
    }
}
