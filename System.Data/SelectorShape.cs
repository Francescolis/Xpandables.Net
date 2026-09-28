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
using System.Linq.Expressions;

namespace System.Data;

/// <summary>
/// The structure of a selector with its constants left out: two selectors that differ only in constant or captured
/// values have equal shapes, so they can share one compiled delegate that takes the constants as an argument.
/// </summary>
/// <remarks>
/// The shape is the pre-order list of every node's type and result type, with the members, methods and constructors
/// the node refers to and an end marker after each node's children (so a variable number of children cannot shift into
/// a sibling), the selector's parameters numbered in declaration order and constants numbered by slot. Members are
/// compared by identity, so two methods of the same name on different types never share a shape.
/// </remarks>
internal sealed class SelectorShape : IEquatable<SelectorShape>
{
	private readonly object?[] _tokens;
	private readonly int _hash;

	private SelectorShape(object?[] tokens)
	{
		_tokens = tokens;
		var hash = new HashCode();
		foreach (object? token in tokens)
		{
			hash.Add(token);
		}

		_hash = hash.ToHashCode();
	}

	/// <summary>
	/// Returns the shape of <paramref name="expression"/>, its constants in slot order, and the expression rewritten so
	/// that each constant reads its slot of <paramref name="constants"/> and each parameter of
	/// <paramref name="replacements"/> is replaced by its value.
	/// </summary>
	/// <param name="expression">The expression to take apart (a selector body, or a whole lambda).</param>
	/// <param name="constants">The <c>object?[]</c> parameter the rewritten expression reads its constants from.</param>
	/// <param name="replacements">The parameters to replace, and what replaces each.</param>
	/// <param name="parameters">The selector's parameters, numbered in this order before the expression is visited:
	/// numbering them by first appearance would give <c>(a, b) =&gt; F(a, b)</c> and <c>(a, b) =&gt; F(b, a)</c> one shape.</param>
	/// <returns>The shape, the constants and the rewritten expression.</returns>
	public static (SelectorShape Shape, object?[] Constants, Expression Rewritten) Create(
		Expression expression,
		ParameterExpression constants,
		IReadOnlyDictionary<ParameterExpression, Expression> replacements,
		IReadOnlyList<ParameterExpression> parameters)
	{
		var writer = new Writer(constants, replacements);
		writer.Declare(parameters);
		Expression rewritten = writer.Visit(expression)!;
		return (new SelectorShape([.. writer.Tokens]), [.. writer.Constants], rewritten);
	}

	/// <inheritdoc/>
	public bool Equals(SelectorShape? other)
	{
		if (other is null || other._hash != _hash || other._tokens.Length != _tokens.Length)
		{
			return false;
		}

		for (int i = 0; i < _tokens.Length; i++)
		{
			if (!Equals(_tokens[i], other._tokens[i]))
			{
				return false;
			}
		}

		return true;
	}

	/// <inheritdoc/>
	public override bool Equals(object? obj) => Equals(obj as SelectorShape);

	/// <inheritdoc/>
	public override int GetHashCode() => _hash;

	private sealed class Writer(ParameterExpression constants, IReadOnlyDictionary<ParameterExpression, Expression> replacements) : ExpressionVisitor
	{
		/// <summary>Closes a node's children.</summary>
		private static readonly object _end = new();

		private readonly Dictionary<ParameterExpression, int> _parameters = [];

		public List<object?> Tokens { get; } = [];

		public List<object?> Constants { get; } = [];

		public void Declare(IReadOnlyList<ParameterExpression> parameters)
		{
			foreach (ParameterExpression parameter in parameters)
			{
				Tokens.Add(parameter.Type);
				_parameters.TryAdd(parameter, _parameters.Count);
			}
		}

		public override Expression? Visit(Expression? node)
		{
			if (node is null)
			{
				Tokens.Add(null);
				return null;
			}

			Tokens.Add(node.NodeType);
			Tokens.Add(node.Type);
			Expression? visited = base.Visit(node);
			Tokens.Add(_end);
			return visited;
		}

		protected override Expression VisitConstant(ConstantExpression node)
		{
			Tokens.Add(Constants.Count);
			Expression slot = Expression.ArrayIndex(constants, Expression.Constant(Constants.Count));
			Constants.Add(node.Value);
			return Expression.Convert(slot, node.Type);
		}

		protected override Expression VisitParameter(ParameterExpression node)
		{
			if (!_parameters.TryGetValue(node, out int index))
			{
				index = _parameters.Count;
				_parameters[node] = index;
			}

			Tokens.Add(index);
			return replacements.TryGetValue(node, out Expression? replacement) ? replacement : node;
		}

		protected override Expression VisitLambda<T>(Expression<T> node)
		{
			foreach (ParameterExpression parameter in node.Parameters)
			{
				Tokens.Add(parameter.Type);
				_parameters.TryAdd(parameter, _parameters.Count);
			}

			return base.VisitLambda(node);
		}

		protected override Expression VisitMember(MemberExpression node)
		{
			Tokens.Add(node.Member);
			return base.VisitMember(node);
		}

		protected override Expression VisitMethodCall(MethodCallExpression node)
		{
			Tokens.Add(node.Method);
			return base.VisitMethodCall(node);
		}

		protected override Expression VisitNew(NewExpression node)
		{
			Tokens.Add(node.Constructor);
			if (node.Members is { } members)
			{
				foreach (Reflection.MemberInfo member in members)
				{
					Tokens.Add(member);
				}
			}

			return base.VisitNew(node);
		}

		protected override Expression VisitUnary(UnaryExpression node)
		{
			Tokens.Add(node.Method);
			return base.VisitUnary(node);
		}

		protected override Expression VisitBinary(BinaryExpression node)
		{
			Tokens.Add(node.Method);
			Tokens.Add(node.IsLiftedToNull);
			return base.VisitBinary(node);
		}

		protected override Expression VisitTypeBinary(TypeBinaryExpression node)
		{
			Tokens.Add(node.TypeOperand);
			return base.VisitTypeBinary(node);
		}

		protected override Expression VisitIndex(IndexExpression node)
		{
			Tokens.Add(node.Indexer);
			return base.VisitIndex(node);
		}

		protected override MemberBinding VisitMemberBinding(MemberBinding node)
		{
			Tokens.Add(node.BindingType);
			Tokens.Add(node.Member);
			MemberBinding visited = base.VisitMemberBinding(node);
			Tokens.Add(_end);
			return visited;
		}

		protected override ElementInit VisitElementInit(ElementInit node)
		{
			Tokens.Add(node.AddMethod);
			ElementInit visited = base.VisitElementInit(node);
			Tokens.Add(_end);
			return visited;
		}
	}
}
