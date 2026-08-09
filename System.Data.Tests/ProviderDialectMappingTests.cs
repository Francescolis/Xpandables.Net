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
/// Covers the single provider-to-dialect mapping.
/// </summary>
/// <remarks>
/// Two implementations previously disagreed. <c>DataConnectionFactory</c> silently defaulted anything
/// unrecognised to <see cref="SqlDialect.SqlServer"/>, while <c>DataSqlBuilderFactory</c> uppercased its input
/// before comparing it against the mixed-case <c>DbProviders</c> constants — leaving those four comparisons
/// unreachable and SQLite unmapped altogether, so <c>Microsoft.Data.Sqlite</c> threw "Unknown database provider"
/// even though a SQLite builder and an <c>AddXDataConnectionSQLite</c> helper both exist.
/// </remarks>
public sealed class ProviderDialectMappingTests
{
    [Theory]
    [InlineData(DbProviders.MsSqlServer.InvariantName, SqlDialect.SqlServer)]
    [InlineData(DbProviders.PostgreSql.InvariantName, SqlDialect.PostgreSql)]
    [InlineData(DbProviders.MySql.InvariantName, SqlDialect.MySql)]
    [InlineData(DbProviders.Oracle.InvariantName, SqlDialect.Oracle)]
    [InlineData(DbProviders.SQLite.InvariantName, SqlDialect.SQLite)]
    public void GetDialect_MapsEveryDeclaredProvider(string provider, SqlDialect expected) =>
        Assert.Equal(expected, DbProviders.GetDialect(provider));

    [Fact]
    public void GetDialect_MapsSQLite() =>
        Assert.Equal(SqlDialect.SQLite, DbProviders.GetDialect("Microsoft.Data.Sqlite"));

    [Theory]
    [InlineData("System.Data.SqlClient", SqlDialect.SqlServer)]
    [InlineData("MySql.Data.MySqlClient", SqlDialect.MySql)]
    [InlineData("Npgsql", SqlDialect.PostgreSql)]
    public void GetDialect_AcceptsLegacyProviderNames(string provider, SqlDialect expected) =>
        Assert.Equal(expected, DbProviders.GetDialect(provider));

    [Fact]
    public void GetDialect_IsCaseInsensitive() =>
        Assert.Equal(SqlDialect.SQLite, DbProviders.GetDialect("MICROSOFT.DATA.SQLITE"));

    [Fact]
    public void GetDialect_UnknownProvider_Throws()
    {
        // Guessing would emit another engine's SQL against a live connection.
        ArgumentException ex = Assert.Throws<ArgumentException>(
            () => DbProviders.GetDialect("Some.Custom.Provider"));

        Assert.Contains("Unknown database provider", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TryGetDialect_UnknownProvider_ReturnsFalse() =>
        Assert.False(DbProviders.TryGetDialect("Some.Custom.Provider", out _));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void TryGetDialect_MissingProvider_ReturnsFalse(string? provider) =>
        Assert.False(DbProviders.TryGetDialect(provider, out _));

    [Theory]
    [InlineData(DbProviders.MsSqlServer.InvariantName, SqlDialect.SqlServer)]
    [InlineData(DbProviders.PostgreSql.InvariantName, SqlDialect.PostgreSql)]
    [InlineData(DbProviders.MySql.InvariantName, SqlDialect.MySql)]
    [InlineData(DbProviders.Oracle.InvariantName, SqlDialect.Oracle)]
    [InlineData(DbProviders.SQLite.InvariantName, SqlDialect.SQLite)]
    public void BuilderFactoryAndProviderMappingAgree(string provider, SqlDialect expected) =>
        Assert.Equal(expected, DataSqlBuilderFactory.GetDialectFromProvider(provider));

    [Fact]
    public void BuilderFactory_CreatesABuilderForEveryDeclaredProvider()
    {
        var factory = new DataSqlBuilderFactory();

        string[] providers =
        [
            DbProviders.MsSqlServer.InvariantName,
            DbProviders.PostgreSql.InvariantName,
            DbProviders.MySql.InvariantName,
            DbProviders.Oracle.InvariantName,
            DbProviders.SQLite.InvariantName,
        ];

        foreach (string provider in providers)
        {
            IDataSqlBuilder builder = factory.Create(provider);

            Assert.Equal(DbProviders.GetDialect(provider), builder.Dialect);
        }
    }
}
