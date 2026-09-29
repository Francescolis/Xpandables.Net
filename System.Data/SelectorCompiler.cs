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
using System.Collections.Concurrent;
using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace System.Data;

/// <summary>
/// Compiles projections from the selector alone — no reflection over the result type — and caches the compiled
/// delegates by <see cref="SelectorShape"/>, so a query rebuilt on every call compiles once per shape.
/// </summary>
/// <remarks>
/// Every form is built with <see cref="Expression.Lambda{TDelegate}(Expression, ParameterExpression[])"/> and compiled
/// with <see cref="LambdaExpression.Compile()"/>: under Native AOT the runtime interprets it. The anonymous types and
/// DTOs a selector constructs need no declaration: the compiler already put their constructor and members in the tree.
/// </remarks>
internal static class SelectorCompiler
{
	/// <summary>The number of distinct shapes the cache holds before it is cleared.</summary>
	internal const int Capacity = 1024;

	// The entity type is part of the key: a selector whose parameter is a base type (object, an interface) has one shape
	// over every entity, but its compiled delegate takes the entity type.
	private static readonly ConcurrentDictionary<(SelectorShape Shape, Kind Kind, Type Result, Type? Data), Delegate> _cache = new();

	// A selector instance is immutable, and its constants are part of it: the delegate built for it (constants bound) is
	// kept with it, so a query executed again does not walk its selector again.
	private static readonly ConditionalWeakTable<LambdaExpression, ClientEntry> _clients = [];
	private static readonly ConditionalWeakTable<LambdaExpression, Func<object?[], object>> _clientMultis = [];
	private static readonly ConditionalWeakTable<LambdaExpression, Delegate> _servers = [];

	private static readonly MethodInfo _readValue = ((Func<DbDataReader, int, Type, object?>)DataRecordValue.ReadObject).Method;
	private static int _compiledCount;
	private static long _shapeBuilds;

	private enum Kind
	{
		Client,
		ClientMulti,
		Server,
	}

	/// <summary>The number of delegates compiled so far (tests observe the cache through it).</summary>
	internal static int CompiledCount => _compiledCount;

	/// <summary>The number of shapes cached.</summary>
	internal static int CachedCount => _cache.Count;

	/// <summary>The number of selector walks (shape builds) so far (tests observe the per-instance cache through it).</summary>
	internal static long ShapeBuilds => Interlocked.Read(ref _shapeBuilds);

	/// <summary>
	/// Returns the projection of a client-evaluated single-parameter selector, or <see langword="null"/> when the selector
	/// is the identity and the entity is the result.
	/// </summary>
	public static Func<TData, TResult>? Client<TData, TResult>(LambdaExpression selector)
	{
		ArgumentNullException.ThrowIfNull(selector);

		if (selector.Body is ParameterExpression && typeof(TResult) == typeof(TData))
		{
			return null;
		}

		if (_clients.TryGetValue(selector, out ClientEntry? entry) && entry.Data == typeof(TData))
		{
			return (Func<TData, TResult>)entry.Projector;
		}

		ParameterExpression constants = Expression.Parameter(typeof(object?[]), "constants");
		ParameterExpression entity = Expression.Parameter(typeof(TData), "entity");
		ParameterExpression original = selector.Parameters[0];
		Expression replacement = original.Type == typeof(TData) ? entity : Expression.Convert(entity, original.Type);

		(SelectorShape shape, object?[] values, Expression body) = Shape(
			selector.Body, constants, new Dictionary<ParameterExpression, Expression> { [original] = replacement }, [original]);

		var compiled = (Func<object?[], TData, TResult>)GetOrCompile((shape, Kind.Client, typeof(TResult), typeof(TData)), () =>
			Expression.Lambda<Func<object?[], TData, TResult>>(Convert(body, typeof(TResult)), constants, entity));

		Func<TData, TResult> projector = item => compiled(values, item);
		_clients.AddOrUpdate(selector, new ClientEntry(typeof(TData), projector));
		return projector;
	}

	/// <summary>Returns the projection of a client-evaluated selector over several entities (a join).</summary>
	public static Func<object?[], object> ClientMulti(LambdaExpression selector)
	{
		ArgumentNullException.ThrowIfNull(selector);
		if (_clientMultis.TryGetValue(selector, out Func<object?[], object>? known))
		{
			return known;
		}

		ParameterExpression constants = Expression.Parameter(typeof(object?[]), "constants");
		ParameterExpression entities = Expression.Parameter(typeof(object?[]), "entities");
		var replacements = new Dictionary<ParameterExpression, Expression>();
		for (int i = 0; i < selector.Parameters.Count; i++)
		{
			ParameterExpression parameter = selector.Parameters[i];
			replacements[parameter] = Expression.Convert(Expression.ArrayIndex(entities, Expression.Constant(i)), parameter.Type);
		}

		(SelectorShape shape, object?[] values, Expression body) = Shape(selector.Body, constants, replacements, selector.Parameters);

		var compiled = (Func<object?[], object?[], object>)GetOrCompile((shape, Kind.ClientMulti, typeof(object), null), () =>
			Expression.Lambda<Func<object?[], object?[], object>>(Convert(body, typeof(object)), constants, entities));

		Func<object?[], object> projector = items => compiled(values, items);
		_clientMultis.AddOrUpdate(selector, projector);
		return projector;
	}

	/// <summary>
	/// Returns the reader of a server-evaluated projection: the SQL selected the selector's arguments in order
	/// (constructor arguments, then member assignments), so each argument reads
	/// the column at its position.
	/// </summary>
	/// <exception cref="NotSupportedException">The selector is not a construction the SQL builder projects.</exception>
	public static Func<DbDataReader, TResult> Server<TResult>(LambdaExpression selector)
	{
		ArgumentNullException.ThrowIfNull(selector);
		if (_servers.TryGetValue(selector, out Delegate? known) && known is Func<DbDataReader, TResult> typed)
		{
			return typed;
		}

		// The arguments become column reads, so the constants the shape lifts out are never read.
		ParameterExpression constants = Expression.Parameter(typeof(object?[]), "constants");
		(SelectorShape shape, _, _) = Shape(selector, constants, new Dictionary<ParameterExpression, Expression>(), []);

		var read = (Func<DbDataReader, TResult>)GetOrCompile((shape, Kind.Server, typeof(TResult), null), () =>
		{
			ParameterExpression reader = Expression.Parameter(typeof(DbDataReader), "reader");
			return Expression.Lambda<Func<DbDataReader, TResult>>(Convert(ServerBody(selector, reader), typeof(TResult)), reader);
		});
		_servers.AddOrUpdate(selector, read);
		return read;
	}

	private static (SelectorShape Shape, object?[] Constants, Expression Rewritten) Shape(
		Expression expression,
		ParameterExpression constants,
		IReadOnlyDictionary<ParameterExpression, Expression> replacements,
		IReadOnlyList<ParameterExpression> parameters)
	{
		_ = Interlocked.Increment(ref _shapeBuilds);
		return SelectorShape.Create(expression, constants, replacements, parameters);
	}

	private static Expression ServerBody(LambdaExpression selector, ParameterExpression reader)
	{
		int ordinal = 0;
		switch (selector.Body)
		{
			case NewExpression construction:
				return Construct(construction, reader, ref ordinal);

			case MemberInitExpression initialization:
				NewExpression constructed = Construct(initialization.NewExpression, reader, ref ordinal);
				var bindings = new MemberBinding[initialization.Bindings.Count];
				for (int i = 0; i < bindings.Length; i++)
				{
					bindings[i] = initialization.Bindings[i] is MemberAssignment assignment
						? assignment.Update(Read(assignment.Expression, reader, ref ordinal))
						: throw Unsupported(selector);
				}

				return initialization.Update(constructed, bindings);

			default:
				throw Unsupported(selector);
		}
	}

	private static NewExpression Construct(NewExpression construction, ParameterExpression reader, ref int ordinal)
	{
		var arguments = new Expression[construction.Arguments.Count];
		for (int i = 0; i < arguments.Length; i++)
		{
			arguments[i] = Read(construction.Arguments[i], reader, ref ordinal);
		}

		// Update keeps the constructor and members the compiler put in the tree (Expression.New with members would
		// look them up again, which the trimmer cannot follow).
		return construction.Update(arguments);
	}

	// An argument the SQL projected as one column (an entity argument makes the selector client-evaluated).
	private static UnaryExpression Read(Expression argument, ParameterExpression reader, ref int ordinal)
	{
		Expression read = Expression.Call(_readValue, reader, Expression.Constant(ordinal++), Expression.Constant(argument.Type, typeof(Type)));
		return Expression.Convert(read, argument.Type);
	}

	private static Expression Convert(Expression body, Type type) =>
		body.Type == type ? body : Expression.Convert(body, type);

	private static NotSupportedException Unsupported(LambdaExpression selector) =>
		new($"The selector '{selector}' cannot be read from a server projection: construct the result with 'new' and assign its members directly.");

	private static Delegate GetOrCompile((SelectorShape, Kind, Type, Type?) key, Func<LambdaExpression> build)
	{
		if (_cache.TryGetValue(key, out Delegate? cached))
		{
			return cached;
		}

		Delegate compiled = build().Compile();
		Interlocked.Increment(ref _compiledCount);

		// ponytail: clear-all on overflow; an LRU if a workload is seen thrashing it.
		if (_cache.Count >= Capacity)
		{
			_cache.Clear();
		}

		return _cache.GetOrAdd(key, compiled);
	}

	/// <summary>The projection built for a client selector, and the entity type it was built for.</summary>
	private sealed record ClientEntry(Type Data, Delegate Projector);
}
