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
using System.Data.Common;
using System.Runtime.CompilerServices;

namespace System.Data;

/// <summary>
/// The data source of an <see cref="IDataConnectionFactory"/> that does not provide one: its connections come from
/// the factory. One per factory, for the factory's lifetime.
/// </summary>
internal sealed class DataConnectionFactoryDataSource : DbDataSource
{
	private static readonly ConditionalWeakTable<IDataConnectionFactory, DataConnectionFactoryDataSource> _sources = [];

	private readonly IDataConnectionFactory _factory;

	private DataConnectionFactoryDataSource(IDataConnectionFactory factory) => _factory = factory;

	/// <summary>Returns the data source of <paramref name="factory"/>.</summary>
	public static DbDataSource For(IDataConnectionFactory factory)
	{
		ArgumentNullException.ThrowIfNull(factory);
		return _sources.GetValue(factory, static factory => new DataConnectionFactoryDataSource(factory));
	}

	/// <inheritdoc />
	public override string ConnectionString => _factory.ConnectionString;

	/// <inheritdoc />
	protected override DbConnection CreateDbConnection() => _factory.CreateConnection();

	/// <inheritdoc />
	protected override DbConnection OpenDbConnection() => _factory.CreateOpenConnection();

	/// <inheritdoc />
	protected override async ValueTask<DbConnection> OpenDbConnectionAsync(CancellationToken cancellationToken = default) =>
		await _factory.CreateOpenConnectionAsync(cancellationToken).ConfigureAwait(false);
}
