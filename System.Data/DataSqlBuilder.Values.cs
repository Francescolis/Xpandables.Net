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

public partial class DataSqlBuilder
{
	/// <summary>Writes a value known at translation time: <c>NULL</c>, or a parameter typed like the target column.</summary>
	private static void WriteConstantValue(SqlWriter w, object? value, ColumnBinding? targetColumn)
	{
		if (value is null)
		{
			w.Write("NULL");
			return;
		}

		WriteValueParameter(w, value, targetColumn);
	}

	/// <summary>
	/// Writes <paramref name="value"/>, typed like <paramref name="column"/>: a parameter, or the <c>NULL</c> literal for a
	/// null value.
	/// </summary>
	private static void WriteValueParameter(SqlWriter w, object? value, ColumnBinding? column) =>
		w.Write(ValueText(w, CreateSqlParameter(w.NextParameterName, value, column)));

	/// <summary>
	/// The text of a value: <c>NULL</c> when the value to bind is null (a data value holding null included), otherwise the
	/// placeholder of <paramref name="parameter"/>, declared now. A null binds no parameter: a statement carries only the
	/// values it needs.
	/// </summary>
	private static string ValueText(SqlWriter w, in SqlParameter parameter) =>
		parameter.Value is null ? "NULL" : w.AddParameter(parameter);

	/// <summary>
	/// Writes the placeholder of a compiled-query argument slot. The value is not known here;
	/// <see cref="CompiledDataQueryBase{TData, TResult}"/> fills it in at execution time. An enum bound to a text column is
	/// stored under its name, as <see cref="CreateSqlParameter"/> does for a constant; here that conversion is deferred through
	/// the parameter's transform.
	/// </summary>
	private static void WriteArgumentSlot(SqlWriter w, int slot, Type slotType, ColumnBinding? targetColumn)
	{
		Type valueType = Nullable.GetUnderlyingType(slotType) ?? slotType;

		// A data value argument is bound as its primitive, unwrapped at execution time.
		Func<IReadOnlyList<object?>, object?>? read = null;
		if (DataValues.TryGetPrimitiveType(valueType, out Type? primitive))
		{
			valueType = Nullable.GetUnderlyingType(primitive) ?? primitive;
			read = arguments => arguments[slot] is { } value && DataValues.TryUnwrap(value, out object? unwrapped) ? unwrapped : arguments[slot];
		}

		bool enumAsText = valueType.IsEnum && targetColumn is not null && IsStringSqlType(targetColumn.SqlTypeName);
		Func<IReadOnlyList<object?>, object?>? transform = (enumAsText, read) switch
		{
			(true, null) => arguments => arguments[slot]?.ToString(),
			(true, { } unwrap) => arguments => unwrap(arguments)?.ToString(),
			(false, var unwrap) => unwrap,
		};

		w.WriteParameter(name => new SqlParameter
		{
			Name = name,
			Type = enumAsText ? typeof(string) : valueType,
			ArgumentIndex = slot,
			ArgumentTransform = transform
		});
	}

	/// <summary>Creates a parameter while respecting the mapped SQL type of an entity column.</summary>
	private static SqlParameter CreateSqlParameter(string name, object? value, ColumnBinding? column)
	{
		// A data value is bound as its primitive; a primitive enum then follows the enum rules below. A column that holds
		// no data value needs no lookup.
		if (value is not null && (column is null || column.ValueType is not null) && DataValues.TryUnwrap(value, out object? primitive))
		{
			value = primitive;
		}

		// A nullable enum column is an enum column: its values are bound the same way.
		Type? columnType = column?.UnderlyingType;
		if (value is not null && column is not null && columnType!.IsEnum)
		{
			if (IsStringSqlType(column.SqlTypeName))
			{
				if (value is string enumText && Enum.TryParse(columnType, enumText, ignoreCase: true, out object? parsed))
				{
					value = parsed;
				}

				// A text column stores the NAME. That is what DataScalarConverter reads back with Enum.Parse, and what anyone
				// querying the table by hand expects to see. A value with no declared name - a flags combination, or an
				// integer outside the enum - still renders as its number, because that is what ToString() gives it; nothing
				// else can represent such a value, and Enum.Parse reads it back unchanged.
				Type enumType = value.GetType().IsEnum ? value.GetType() : columnType;
				object enumValue = value.GetType().IsEnum ? value : Enum.ToObject(enumType, value);
				value = enumValue.ToString();
			}
			else if (value is string enumText && Enum.TryParse(columnType, enumText, ignoreCase: true, out object? parsed))
			{
				value = parsed;
			}
		}

		return new SqlParameter
		{
			Name = name,
			Value = value,
			Type = value?.GetType().IsEnum == true ? value.GetType() : null
		};
	}

	private static bool IsStringSqlType(string? sqlTypeName)
	{
		if (string.IsNullOrWhiteSpace(sqlTypeName))
		{
			return false;
		}

		string type = sqlTypeName.Trim().ToUpperInvariant();
		return type.Contains("CHAR", StringComparison.Ordinal)
			|| type.Contains("TEXT", StringComparison.Ordinal)
			|| type.Contains("CLOB", StringComparison.Ordinal)
			|| type.Contains("STRING", StringComparison.Ordinal);
	}

	private static bool TryEvaluateConstant(Expression expression, out object? value)
	{
		value = null;
		if (ContainsParameter(expression))
		{
			return false;
		}

		// A captured local reaches here as a field read off the closure object, and a literal as a constant. Both are the
		// overwhelmingly common shapes, and reading them directly avoids building and compiling a lambda for every
		// constant in every predicate of every query.
		if (TryReadWithoutCompiling(expression, out value))
		{
			return true;
		}

		try
		{
			value = Expression.Lambda<Func<object?>>(
				Expression.Convert(expression, typeof(object))).Compile(preferInterpretation: true)();
			return true;
		}
		catch (InvalidOperationException)
		{
			return false;
		}
		catch (NullReferenceException exception)
		{
			throw new InvalidOperationException($"Evaluating '{expression}' failed: a member was read on null.", exception);
		}
	}

	/// <summary>
	/// Reads a parameter-free expression whose value is a constant, a static member, or a chain of member accesses rooted in
	/// one — without compiling anything. Returns <see langword="false"/> for any other shape, leaving the caller to fall back
	/// to compiling the expression.
	/// </summary>
	/// <remarks>
	/// A numeric conversion is deliberately not folded away: the value produced here becomes a SQL parameter, and skipping a
	/// <c>(long)</c> would hand the provider an <see cref="int"/> instead. Only conversions the CLR performs by reference or
	/// boxing are transparent.
	/// </remarks>
	private static bool TryReadWithoutCompiling(Expression expression, out object? value)
	{
		switch (expression)
		{
			case ConstantExpression constant:
				value = constant.Value;
				return true;

			case UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } unary
				when unary.Type.IsAssignableFrom(unary.Operand.Type):
				return TryReadWithoutCompiling(unary.Operand, out value);

			// A static field or property has no instance to read it from.
			case MemberExpression { Expression: null } staticMember:
				return TryReadMember(staticMember.Member, instance: null, out value);

			case MemberExpression member
				when TryReadWithoutCompiling(member.Expression!, out object? instance) && instance is not null:
				return TryReadMember(member.Member, instance, out value);

			default:
				value = null;
				return false;
		}
	}

	private static bool TryReadMember(MemberInfo member, object? instance, out object? value)
	{
		switch (member)
		{
			case FieldInfo field:
				value = field.GetValue(instance);
				return true;

			case PropertyInfo { CanRead: true } property when property.GetIndexParameters().Length == 0:
				value = property.GetValue(instance);
				return true;

			default:
				value = null;
				return false;
		}
	}

	// Whether a node contains a lambda parameter or an argument slot of a compiled query. The common shapes (a literal, a
	// captured local, a static member, a column, a conversion of one) answer at once. Any other node is answered once,
	// bottom-up, for the statement being written: asking afresh at every node would be a walk per node, quadratic in the
	// tree size. The answers are forgotten when the next statement starts and when this one is written, so no expression,
	// nor what it captured, outlives its statement here.
	[ThreadStatic]
	private static Dictionary<Expression, bool>? _containsParameter;

	/// <summary>Forgets what the previous statement's translation remembered (<see cref="SqlWriter"/> calls it).</summary>
	internal static void ForgetTranslation()
	{
		if (_containsParameter is { Count: > 0 } known)
		{
			// A large tree leaves a large table: let it go rather than keep its capacity for the thread's life.
			if (known.Count > 1024)
			{
				_containsParameter = null;
			}
			else
			{
				known.Clear();
			}
		}
	}

	/// <summary>Forgets what a statement's translation remembered when its build ends, written or failed.</summary>
	private readonly ref struct TranslationScope
	{
		[SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "A using statement calls an instance Dispose.")]
		public void Dispose() => ForgetTranslation();
	}

	private static bool ContainsParameter(Expression expression)
	{
		for (Expression? node = expression; ;)
		{
			switch (node)
			{
				case null or ConstantExpression:
					return false;
				case ParameterExpression:
					return true;
				case MemberExpression member:
					if (DataQueryArgs.TryGetSlot(member.Member, out _))
					{
						return true;
					}

					node = member.Expression;
					continue;
				case UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } unary:
					node = unary.Operand;
					continue;
				default:
					Dictionary<Expression, bool> known = _containsParameter ??= new(ReferenceEqualityComparer.Instance);
					if (!known.TryGetValue(node, out bool found))
					{
						_ = new ParameterMarker(known).Visit(node);
						found = known[node];
					}

					return found;
			}
		}
	}

	/// <summary>Records, for every node of a tree, whether its subtree contains a parameter or an argument slot.</summary>
	private sealed class ParameterMarker(Dictionary<Expression, bool> known) : ExpressionVisitor
	{
		private bool _found;

		public override Expression? Visit(Expression? node)
		{
			if (node is null)
			{
				return null;
			}

			if (known.TryGetValue(node, out bool found))
			{
				_found |= found;
				return node;
			}

			bool outer = _found;

			// An argument slot of a compiled query is a value supplied at execution time, so any expression containing one
			// is no more a constant than one containing a lambda parameter.
			_found = node is ParameterExpression
				|| (node is MemberExpression member && DataQueryArgs.TryGetSlot(member.Member, out _));
			_ = base.Visit(node);

			bool result = _found;
			known[node] = result;
			_found = outer || result;
			return node;
		}
	}

	/// <summary>Extracts a constant value from an expression.</summary>
	private static object? ExtractConstantValue(Expression expression)
	{
		if (DataQueryArgs.ContainsSlot(expression))
		{
			throw new NotSupportedException(
				"A compiled-query argument cannot be used here. An argument slot stands for one scalar " +
				"value; it cannot supply a collection for an IN clause or a value the SQL text is built from.");
		}

		return expression switch
		{
			ConstantExpression constant => constant.Value,
			MemberExpression member => ExtractValueFromMemberExpression(member),
			UnaryExpression { NodeType: ExpressionType.Convert } unary => ExtractConstantValue(unary.Operand),
			_ when TryReadWithoutCompiling(expression, out object? read) => read,
			_ => Expression.Lambda<Func<object?>>(Expression.Convert(expression, typeof(object))).Compile(preferInterpretation: true)()
		};
	}

	/// <summary>Extracts a value from a member expression (a closure variable, a static member, a nested member).</summary>
	private static object? ExtractValueFromMemberExpression(MemberExpression member)
	{
		object? container;
		switch (member.Expression)
		{
			case ConstantExpression constant:
				container = constant.Value;
				break;
			case MemberExpression innerMember:
				container = ExtractValueFromMemberExpression(innerMember);
				break;
			case null:
				return ReadMember(member, null);
			default:
				throw new NotSupportedException($"Cannot extract value from member expression: {member}");
		}

		return container is null ? null : ReadMember(member, container);

		static object? ReadMember(MemberExpression member, object? container) => member.Member switch
		{
			FieldInfo field => field.GetValue(container),
			PropertyInfo property => property.GetValue(container),
			_ => throw new NotSupportedException($"Member type '{member.Member.MemberType}' is not supported.")
		};
	}

	/// <summary>Extracts the values of a constant enumerable expression, for an <c>IN</c> clause.</summary>
	private static IReadOnlyList<object?> ExtractCollectionValues(Expression expression)
	{
		if (DataQueryArgs.ContainsSlot(expression))
		{
			throw new NotSupportedException(
				"A compiled-query argument cannot supply the collection of an IN clause: the SQL text " +
				"depends on how many values there are. Build the query with the values, or query per value.");
		}

		return ExtractCollectionValuesInternal(UnwrapConversion(expression));
	}

	private static IReadOnlyList<object?> ExtractCollectionValuesInternal(Expression expression)
	{
		return expression switch
		{
			ConstantExpression constant => ExtractEnumerableValues(constant.Value),
			MemberExpression member => ExtractEnumerableValues(ExtractValueFromMemberExpression(member)),
			NewArrayExpression newArray => newArray.Expressions.Select(ExtractConstantValue).ToList(),
			ListInitExpression listInit => listInit.Initializers
				.SelectMany(init => init.Arguments)
				.Select(ExtractConstantValue)
				.ToList(),
			MethodCallExpression methodCall when IsReadOnlySpanImplicitConversion(methodCall)
				=> ExtractCollectionValuesInternal(methodCall.Arguments[0]),
			MethodCallExpression methodCall when !ContainsEntityParameter(methodCall)
				=> ExtractEnumerableValues(EvaluateExpression(methodCall)),
			UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.Quote } unary
				=> ExtractCollectionValuesInternal(unary.Operand),
			_ => throw new NotSupportedException("Contains requires a constant enumerable collection expression.")
		};
	}

	private static bool IsReadOnlySpanImplicitConversion(MethodCallExpression methodCall)
	{
		return methodCall.Method.Name == "op_Implicit"
			&& methodCall.Method.ReturnType.IsGenericType
			&& methodCall.Method.ReturnType.GetGenericTypeDefinition() == typeof(ReadOnlySpan<>)
			&& methodCall.Arguments.Count == 1;
	}

	private static object? EvaluateExpression(Expression expression)
	{
		try
		{
			UnaryExpression converted = Expression.Convert(expression, typeof(object));
			return Expression.Lambda<Func<object?>>(converted).Compile(preferInterpretation: true)();
		}
		catch (Exception exception)
		{
			throw new NotSupportedException("Contains requires a constant enumerable collection expression.", exception);
		}
	}

	private static bool ContainsEntityParameter(Expression expression)
		=> new ParameterExpressionVisitor().HasParameter(expression);

	private sealed class ParameterExpressionVisitor : ExpressionVisitor
	{
		private bool _hasParameter;

		public bool HasParameter(Expression expression)
		{
			_hasParameter = false;
			Visit(expression);
			return _hasParameter;
		}

		public override Expression? Visit(Expression? node)
		{
			if (node is ParameterExpression)
			{
				_hasParameter = true;
			}

			return base.Visit(node);
		}
	}

	[SuppressMessage("Performance", "CA1859:Use concrete types when possible for improved performance", Justification = "The branches return arrays and lists; the interface is the common type.")]
	private static IReadOnlyList<object?> ExtractEnumerableValues(object? value)
	{
		if (value == null)
		{
			return [];
		}

		if (value is string)
		{
			throw new NotSupportedException("A string value cannot be used as a collection for Contains translation. Use a List<string> or string[] instead.");
		}

		if (value is Collections.IEnumerable enumerable)
		{
			var list = new List<object?>();
			foreach (object? item in enumerable)
			{
				list.Add(item);
			}

			return list;
		}

		throw new NotSupportedException("Contains requires an enumerable collection value.");
	}

	private static Expression UnwrapConversion(Expression expression)
	{
		while (expression is UnaryExpression unary
			   && (unary.NodeType == ExpressionType.Convert || unary.NodeType == ExpressionType.Quote))
		{
			expression = unary.Operand;
		}

		return expression;
	}

	private static bool IsEntityMemberExpression(Expression expression)
		=> expression is MemberExpression { Expression: ParameterExpression };
}
