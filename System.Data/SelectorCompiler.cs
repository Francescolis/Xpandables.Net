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
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace System.Data;

/// <summary>
/// Compiles client-side selectors once per structure. A selector's constants — the values it captured — are
/// lifted into an array argument, so that selectors differing only in those values (a query rebuilt per call, with
/// the same lambda and new captures) share one compiled delegate, bound to each selector's own values.
/// </summary>
internal static class SelectorCompiler
{
	private const int Capacity = 1024;

	private static readonly BoundedCache<SelectorShape, Delegate> _compiled = new(Capacity);

	// Weak on the selector instance: the bound delegate of a selector kept in a static field or a compiled query is
	// found without walking the tree again.
	private static readonly ConditionalWeakTable<LambdaExpression, StrongBox<Delegate?>> _projectors = [];
	private static readonly ConditionalWeakTable<LambdaExpression, Func<object?[], object>> _invokers = [];

	/// <summary>
	/// Returns the projection of a single-parameter selector, or <see langword="null"/> for the identity, whose
	/// materialised entity is the result.
	/// </summary>
	[RequiresUnreferencedCode("Reads members of the mapped type reflectively; the trimmer cannot see which members are used.")]
	public static Func<TData, TResult>? GetProjector<TData, TResult>(LambdaExpression selector)
		where TData : class
	{
		if (_projectors.TryGetValue(selector, out StrongBox<Delegate?>? known))
		{
			return (Func<TData, TResult>?)known.Value;
		}

		ParameterExpression parameter = selector.Parameters[0];
		if (!parameter.Type.IsAssignableTo(typeof(TData)))
		{
			throw new InvalidOperationException("Selector parameter type must match the data type.");
		}

		Func<TData, TResult>? projector = null;

		if (!(selector.Body is ParameterExpression && typeof(TResult) == typeof(TData)))
		{
			Expression body = selector.Body.Type == typeof(TResult) ? selector.Body : Expression.Convert(selector.Body, typeof(TResult));

			if (Lift(Expression.Lambda(typeof(Func<TData, TResult>), body, parameter)) is { } lifted)
			{
				var compiled = (Func<object?[], TData, TResult>)_compiled.GetOrAdd(lifted.Shape, _ => lifted.Build<Func<object?[], TData, TResult>>());
				object?[] values = lifted.Values;
				projector = entity => compiled(values, entity);
			}
			else
			{
				projector = Expression.Lambda<Func<TData, TResult>>(body, parameter).Compile();
			}
		}

		_projectors.AddOrUpdate(selector, new StrongBox<Delegate?>(projector));
		return projector;
	}

	/// <summary>
	/// Returns a multi-parameter selector as a <c>Func&lt;object?[], object&gt;</c> adapter, so a row costs one
	/// delegate call rather than a <see cref="Delegate.DynamicInvoke"/>.
	/// </summary>
	public static Func<object?[], object> GetInvoker(LambdaExpression selector)
	{
		if (_invokers.TryGetValue(selector, out Func<object?[], object>? known))
		{
			return known;
		}

		ParameterExpression args = Expression.Parameter(typeof(object?[]), "args");
		var arguments = new Expression[selector.Parameters.Count];
		for (int i = 0; i < arguments.Length; i++)
		{
			arguments[i] = Expression.Convert(
				Expression.ArrayIndex(args, Expression.Constant(i)),
				selector.Parameters[i].Type);
		}

		// The selector's body, over the array's elements: an Invoke of the lambda would keep it, and its captures,
		// in the compiled delegate.
		var replacements = new Dictionary<ParameterExpression, Expression>();
		for (int i = 0; i < arguments.Length; i++)
		{
			replacements[selector.Parameters[i]] = arguments[i];
		}

		Expression body = Expression.Convert(new ParameterSubstitution(replacements).Visit(selector.Body), typeof(object));
		Expression<Func<object?[], object>> adapter = Expression.Lambda<Func<object?[], object>>(body, args);

		Func<object?[], object> invoker;
		if (Lift(adapter) is { } lifted)
		{
			var compiled = (Func<object?[], object?[], object>)_compiled.GetOrAdd(lifted.Shape, _ => lifted.Build<Func<object?[], object?[], object>>());
			object?[] values = lifted.Values;
			invoker = row => compiled(values, row);
		}
		else
		{
			invoker = adapter.Compile();
		}

		_invokers.AddOrUpdate(selector, invoker);
		return invoker;
	}

	/// <summary>
	/// Lifts the constants of <paramref name="lambda"/> into an array parameter prepended to its parameters, and
	/// computes its structure; <see langword="null"/> when it holds a node whose structure is not captured.
	/// </summary>
	private static LiftedSelector? Lift(LambdaExpression lambda)
	{
		var lifter = new ConstantLifter();
		lifter.Key.Add(lambda.Type);
		foreach (ParameterExpression parameter in lambda.Parameters)
		{
			lifter.Declare(parameter);
		}

		Expression body = lifter.Visit(lambda.Body);
		if (lifter.Unsupported)
		{
			return null;
		}

		return new LiftedSelector(
			new SelectorShape([.. lifter.Key]),
			[.. lifter.Values],
			lifter.ValuesParameter,
			body,
			lambda.Parameters);
	}

	private sealed class LiftedSelector(
		SelectorShape shape,
		object?[] values,
		ParameterExpression valuesParameter,
		Expression body,
		IReadOnlyList<ParameterExpression> parameters)
	{
		public SelectorShape Shape { get; } = shape;

		public object?[] Values { get; } = values;

		public TDelegate Build<TDelegate>()
			where TDelegate : Delegate =>
			Expression.Lambda<TDelegate>(body, [valuesParameter, .. parameters]).Compile();
	}

	/// <summary>
	/// The structure of a selector: node types, types, members, methods and parameter positions, with the constant
	/// values left out. Two selectors of one structure compile to the same code.
	/// </summary>
	private sealed class SelectorShape(object?[] parts) : IEquatable<SelectorShape>
	{
		private readonly object?[] _parts = parts;
		private readonly int _hash = Hash(parts);

		public bool Equals(SelectorShape? other)
		{
			if (other is null || other._hash != _hash || other._parts.Length != _parts.Length)
			{
				return false;
			}

			for (int i = 0; i < _parts.Length; i++)
			{
				if (!Equals(_parts[i], other._parts[i]))
				{
					return false;
				}
			}

			return true;
		}

		public override bool Equals(object? obj) => Equals(obj as SelectorShape);

		public override int GetHashCode() => _hash;

		private static int Hash(object?[] parts)
		{
			var hash = new HashCode();
			foreach (object? part in parts)
			{
				hash.Add(part);
			}

			return hash.ToHashCode();
		}
	}

	/// <summary>Replaces each constant by an element of the values array, and records the structure.</summary>
	private sealed class ConstantLifter : ExpressionVisitor
	{
		private readonly Dictionary<ParameterExpression, int> _parameters = [];

		public ParameterExpression ValuesParameter { get; } = Expression.Parameter(typeof(object?[]), "values");

		public List<object?> Key { get; } = [];

		public List<object?> Values { get; } = [];

		public bool Unsupported { get; private set; }

		public void Declare(ParameterExpression parameter)
		{
			_parameters[parameter] = _parameters.Count;
			Key.Add(parameter.Type);
		}

		[return: NotNullIfNotNull(nameof(node))]
		public override Expression? Visit(Expression? node)
		{
			if (node is null)
			{
				Key.Add(null);
				return null;
			}

			Key.Add(node.NodeType);
			Key.Add(node.Type);

			switch (node.NodeType)
			{
				case ExpressionType.Block:
				case ExpressionType.Loop:
				case ExpressionType.Goto:
				case ExpressionType.Label:
				case ExpressionType.Switch:
				case ExpressionType.Try:
				case ExpressionType.Extension:
				case ExpressionType.Dynamic:
				case ExpressionType.RuntimeVariables:
				case ExpressionType.DebugInfo:
					Unsupported = true;
					return node;
				default:
					return base.Visit(node);
			}
		}

		protected override Expression VisitConstant(ConstantExpression node)
		{
			int index = Values.Count;
			Values.Add(node.Value);
			return Expression.Convert(
				Expression.ArrayIndex(ValuesParameter, Expression.Constant(index)),
				node.Type);
		}

		protected override Expression VisitParameter(ParameterExpression node)
		{
			if (_parameters.TryGetValue(node, out int position))
			{
				Key.Add(position);
			}
			else
			{
				Unsupported = true;
			}

			return node;
		}

		protected override Expression VisitLambda<T>(Expression<T> node)
		{
			foreach (ParameterExpression parameter in node.Parameters)
			{
				Declare(parameter);
			}

			return base.VisitLambda(node);
		}

		protected override Expression VisitMember(MemberExpression node)
		{
			Key.Add(node.Member);
			return base.VisitMember(node);
		}

		protected override Expression VisitMethodCall(MethodCallExpression node)
		{
			Key.Add(node.Method);
			return base.VisitMethodCall(node);
		}

		protected override Expression VisitNew(NewExpression node)
		{
			Key.Add(node.Constructor);
			Key.Add(node.Members?.Count ?? -1);
			if (node.Members is not null)
			{
				foreach (MemberInfo member in node.Members)
				{
					Key.Add(member);
				}
			}

			return base.VisitNew(node);
		}

		protected override Expression VisitUnary(UnaryExpression node)
		{
			Key.Add(node.Method);
			return base.VisitUnary(node);
		}

		protected override Expression VisitBinary(BinaryExpression node)
		{
			Key.Add(node.Method);
			Key.Add(node.IsLiftedToNull);
			return base.VisitBinary(node);
		}

		protected override Expression VisitTypeBinary(TypeBinaryExpression node)
		{
			Key.Add(node.TypeOperand);
			return base.VisitTypeBinary(node);
		}

		protected override Expression VisitIndex(IndexExpression node)
		{
			Key.Add(node.Indexer);
			return base.VisitIndex(node);
		}

		protected override Expression VisitMemberInit(MemberInitExpression node)
		{
			Key.Add(node.Bindings.Count);
			return base.VisitMemberInit(node);
		}

		protected override MemberBinding VisitMemberBinding(MemberBinding node)
		{
			Key.Add(node.BindingType);
			Key.Add(node.Member);
			return base.VisitMemberBinding(node);
		}

		protected override Expression VisitListInit(ListInitExpression node)
		{
			Key.Add(node.Initializers.Count);
			return base.VisitListInit(node);
		}

		protected override ElementInit VisitElementInit(ElementInit node)
		{
			Key.Add(node.AddMethod);
			Key.Add(node.Arguments.Count);
			return base.VisitElementInit(node);
		}

		protected override Expression VisitNewArray(NewArrayExpression node)
		{
			Key.Add(node.Expressions.Count);
			return base.VisitNewArray(node);
		}

		protected override Expression VisitInvocation(InvocationExpression node)
		{
			Key.Add(node.Arguments.Count);
			return base.VisitInvocation(node);
		}
	}

	/// <summary>Replaces parameters by expressions.</summary>
	private sealed class ParameterSubstitution(Dictionary<ParameterExpression, Expression> replacements) : ExpressionVisitor
	{
		protected override Expression VisitParameter(ParameterExpression node) =>
			replacements.TryGetValue(node, out Expression? replacement) ? replacement : node;
	}
}
