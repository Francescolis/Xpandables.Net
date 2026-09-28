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
using System.Diagnostics.CodeAnalysis;

namespace System.Data;

/// <summary>
/// Executes compiled queries against a repository: each method binds the arguments and hands the
/// bound query to the matching <see cref="IDataRepository{TData}"/> member, which reuses the SQL
/// produced when the query first met the repository's builder.
/// </summary>
public static class CompiledDataQueryExtensions
{
	/// <summary>
	/// Executes the compiled query and streams the results.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static IAsyncEnumerable<TResult> QueryAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TResult> query,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QueryAsync(query.Bind(), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and returns the first result, or the default value when there is none.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static Task<TResult?> QueryFirstOrDefaultAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TResult> query,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QueryFirstOrDefaultAsync(query.Bind(), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and returns its single result, or the default value when there is none.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static Task<TResult?> QuerySingleOrDefaultAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TResult> query,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QuerySingleOrDefaultAsync(query.Bind(), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query's COUNT statement.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	public static Task<long> CountAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TResult> query,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.CountAsync(query.Bind(), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and streams the results.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg">The value bound to the query's argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static IAsyncEnumerable<TResult> QueryAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg, TResult> query,
		TArg arg,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QueryAsync(query.Bind(arg), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and returns the first result, or the default value when there is none.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg">The value bound to the query's argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static Task<TResult?> QueryFirstOrDefaultAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg, TResult> query,
		TArg arg,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QueryFirstOrDefaultAsync(query.Bind(arg), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and returns its single result, or the default value when there is none.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg">The value bound to the query's argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static Task<TResult?> QuerySingleOrDefaultAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg, TResult> query,
		TArg arg,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QuerySingleOrDefaultAsync(query.Bind(arg), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query's COUNT statement.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg">The value bound to the query's argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	public static Task<long> CountAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg, TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg, TResult> query,
		TArg arg,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.CountAsync(query.Bind(arg), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and streams the results.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static IAsyncEnumerable<TResult> QueryAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QueryAsync(query.Bind(arg1, arg2), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and returns the first result, or the default value when there is none.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static Task<TResult?> QueryFirstOrDefaultAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QueryFirstOrDefaultAsync(query.Bind(arg1, arg2), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and returns its single result, or the default value when there is none.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static Task<TResult?> QuerySingleOrDefaultAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QuerySingleOrDefaultAsync(query.Bind(arg1, arg2), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query's COUNT statement.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	public static Task<long> CountAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.CountAsync(query.Bind(arg1, arg2), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and streams the results.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static IAsyncEnumerable<TResult> QueryAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QueryAsync(query.Bind(arg1, arg2, arg3), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and returns the first result, or the default value when there is none.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static Task<TResult?> QueryFirstOrDefaultAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QueryFirstOrDefaultAsync(query.Bind(arg1, arg2, arg3), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and returns its single result, or the default value when there is none.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static Task<TResult?> QuerySingleOrDefaultAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QuerySingleOrDefaultAsync(query.Bind(arg1, arg2, arg3), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query's COUNT statement.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	public static Task<long> CountAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.CountAsync(query.Bind(arg1, arg2, arg3), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and streams the results.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static IAsyncEnumerable<TResult> QueryAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QueryAsync(query.Bind(arg1, arg2, arg3, arg4), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and returns the first result, or the default value when there is none.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static Task<TResult?> QueryFirstOrDefaultAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QueryFirstOrDefaultAsync(query.Bind(arg1, arg2, arg3, arg4), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and returns its single result, or the default value when there is none.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static Task<TResult?> QuerySingleOrDefaultAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QuerySingleOrDefaultAsync(query.Bind(arg1, arg2, arg3, arg4), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query's COUNT statement.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	public static Task<long> CountAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.CountAsync(query.Bind(arg1, arg2, arg3, arg4), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and streams the results.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="arg5">The value bound to the query's fifth argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static IAsyncEnumerable<TResult> QueryAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		TArg5 arg5,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QueryAsync(query.Bind(arg1, arg2, arg3, arg4, arg5), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and returns the first result, or the default value when there is none.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="arg5">The value bound to the query's fifth argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static Task<TResult?> QueryFirstOrDefaultAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		TArg5 arg5,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QueryFirstOrDefaultAsync(query.Bind(arg1, arg2, arg3, arg4, arg5), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and returns its single result, or the default value when there is none.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="arg5">The value bound to the query's fifth argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static Task<TResult?> QuerySingleOrDefaultAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		TArg5 arg5,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QuerySingleOrDefaultAsync(query.Bind(arg1, arg2, arg3, arg4, arg5), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query's COUNT statement.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="arg5">The value bound to the query's fifth argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	public static Task<long> CountAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		TArg5 arg5,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.CountAsync(query.Bind(arg1, arg2, arg3, arg4, arg5), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and streams the results.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="arg5">The value bound to the query's fifth argument slot.</param>
	/// <param name="arg6">The value bound to the query's sixth argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static IAsyncEnumerable<TResult> QueryAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		TArg5 arg5,
		TArg6 arg6,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QueryAsync(query.Bind(arg1, arg2, arg3, arg4, arg5, arg6), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and returns the first result, or the default value when there is none.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="arg5">The value bound to the query's fifth argument slot.</param>
	/// <param name="arg6">The value bound to the query's sixth argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static Task<TResult?> QueryFirstOrDefaultAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		TArg5 arg5,
		TArg6 arg6,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QueryFirstOrDefaultAsync(query.Bind(arg1, arg2, arg3, arg4, arg5, arg6), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and returns its single result, or the default value when there is none.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="arg5">The value bound to the query's fifth argument slot.</param>
	/// <param name="arg6">The value bound to the query's sixth argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static Task<TResult?> QuerySingleOrDefaultAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		TArg5 arg5,
		TArg6 arg6,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QuerySingleOrDefaultAsync(query.Bind(arg1, arg2, arg3, arg4, arg5, arg6), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query's COUNT statement.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="arg5">The value bound to the query's fifth argument slot.</param>
	/// <param name="arg6">The value bound to the query's sixth argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	public static Task<long> CountAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		TArg5 arg5,
		TArg6 arg6,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.CountAsync(query.Bind(arg1, arg2, arg3, arg4, arg5, arg6), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and streams the results.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="arg5">The value bound to the query's fifth argument slot.</param>
	/// <param name="arg6">The value bound to the query's sixth argument slot.</param>
	/// <param name="arg7">The value bound to the query's seventh argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static IAsyncEnumerable<TResult> QueryAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		TArg5 arg5,
		TArg6 arg6,
		TArg7 arg7,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QueryAsync(query.Bind(arg1, arg2, arg3, arg4, arg5, arg6, arg7), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and returns the first result, or the default value when there is none.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="arg5">The value bound to the query's fifth argument slot.</param>
	/// <param name="arg6">The value bound to the query's sixth argument slot.</param>
	/// <param name="arg7">The value bound to the query's seventh argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static Task<TResult?> QueryFirstOrDefaultAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		TArg5 arg5,
		TArg6 arg6,
		TArg7 arg7,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QueryFirstOrDefaultAsync(query.Bind(arg1, arg2, arg3, arg4, arg5, arg6, arg7), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and returns its single result, or the default value when there is none.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="arg5">The value bound to the query's fifth argument slot.</param>
	/// <param name="arg6">The value bound to the query's sixth argument slot.</param>
	/// <param name="arg7">The value bound to the query's seventh argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static Task<TResult?> QuerySingleOrDefaultAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		TArg5 arg5,
		TArg6 arg6,
		TArg7 arg7,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QuerySingleOrDefaultAsync(query.Bind(arg1, arg2, arg3, arg4, arg5, arg6, arg7), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query's COUNT statement.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="arg5">The value bound to the query's fifth argument slot.</param>
	/// <param name="arg6">The value bound to the query's sixth argument slot.</param>
	/// <param name="arg7">The value bound to the query's seventh argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	public static Task<long> CountAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		TArg5 arg5,
		TArg6 arg6,
		TArg7 arg7,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.CountAsync(query.Bind(arg1, arg2, arg3, arg4, arg5, arg6, arg7), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and streams the results.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="arg5">The value bound to the query's fifth argument slot.</param>
	/// <param name="arg6">The value bound to the query's sixth argument slot.</param>
	/// <param name="arg7">The value bound to the query's seventh argument slot.</param>
	/// <param name="arg8">The value bound to the query's eighth argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static IAsyncEnumerable<TResult> QueryAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		TArg5 arg5,
		TArg6 arg6,
		TArg7 arg7,
		TArg8 arg8,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QueryAsync(query.Bind(arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and returns the first result, or the default value when there is none.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="arg5">The value bound to the query's fifth argument slot.</param>
	/// <param name="arg6">The value bound to the query's sixth argument slot.</param>
	/// <param name="arg7">The value bound to the query's seventh argument slot.</param>
	/// <param name="arg8">The value bound to the query's eighth argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static Task<TResult?> QueryFirstOrDefaultAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		TArg5 arg5,
		TArg6 arg6,
		TArg7 arg7,
		TArg8 arg8,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QueryFirstOrDefaultAsync(query.Bind(arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query and returns its single result, or the default value when there is none.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="arg5">The value bound to the query's fifth argument slot.</param>
	/// <param name="arg6">The value bound to the query's sixth argument slot.</param>
	/// <param name="arg7">The value bound to the query's seventh argument slot.</param>
	/// <param name="arg8">The value bound to the query's eighth argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	[RequiresUnreferencedCode("Materialising rows reads the result type's constructors and properties reflectively.")]
	[RequiresDynamicCode("Materialising rows compiles property setters and constructor factories at run time.")]
	public static Task<TResult?> QuerySingleOrDefaultAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		TArg5 arg5,
		TArg6 arg6,
		TArg7 arg7,
		TArg8 arg8,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.QuerySingleOrDefaultAsync(query.Bind(arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8), cancellationToken);
	}

	/// <summary>
	/// Executes the compiled query's COUNT statement.
	/// </summary>
	/// <param name="repository">The repository to execute against.</param>
	/// <param name="query">The compiled query.</param>
	/// <param name="arg1">The value bound to the query's first argument slot.</param>
	/// <param name="arg2">The value bound to the query's second argument slot.</param>
	/// <param name="arg3">The value bound to the query's third argument slot.</param>
	/// <param name="arg4">The value bound to the query's fourth argument slot.</param>
	/// <param name="arg5">The value bound to the query's fifth argument slot.</param>
	/// <param name="arg6">The value bound to the query's sixth argument slot.</param>
	/// <param name="arg7">The value bound to the query's seventh argument slot.</param>
	/// <param name="arg8">The value bound to the query's eighth argument slot.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	public static Task<long> CountAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8, TResult>(
		this IDataRepository<TData> repository,
		CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8, TResult> query,
		TArg1 arg1,
		TArg2 arg2,
		TArg3 arg3,
		TArg4 arg4,
		TArg5 arg5,
		TArg6 arg6,
		TArg7 arg7,
		TArg8 arg8,
		CancellationToken cancellationToken = default)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(query);
		return repository.CountAsync(query.Bind(arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8), cancellationToken);
	}
}
