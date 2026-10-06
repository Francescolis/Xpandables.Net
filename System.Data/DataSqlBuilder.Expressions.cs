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
using System.Reflection;

using Bindings = System.Collections.Generic.IReadOnlyDictionary<System.Linq.Expressions.ParameterExpression, System.Data.TableBinding>;

namespace System.Data;

public partial class DataSqlBuilder
{
	/// <summary>A sub-expression a hook writes where it chooses, translated at its first write.</summary>
	private SqlFragment Fragment(SqlWriter w, Expression expression, Bindings bindings, ColumnBinding? target = null) =>
		w.Defer(x => WriteExpression(x, expression, bindings, target));

	/// <summary>A condition a hook writes where it chooses, translated at its first write.</summary>
	private SqlFragment BooleanFragment(SqlWriter w, Expression expression, Bindings bindings) =>
		w.Defer(x => WriteBooleanOperand(x, expression, bindings));

	/// <summary>Writes a LINQ expression as SQL.</summary>
	private void WriteExpression(SqlWriter w, Expression expression, Bindings bindings, ColumnBinding? target = null)
	{
		if (DataQueryArgs.TryGetSlot(expression, out int slot, out Type? slotType))
		{
			WriteArgumentSlot(w, slot, slotType, target);
			return;
		}

		if (TryEvaluateConstant(expression, out object? evaluated))
		{
			WriteConstantValue(w, evaluated, target);
			return;
		}

		switch (expression)
		{
			case BinaryExpression binary:
				WriteBinary(w, binary, bindings);
				break;
			case UnaryExpression unary:
				WriteUnary(w, unary, bindings);
				break;
			case MemberExpression member:
				WriteMember(w, member, bindings, target);
				break;
			case ConstantExpression constant:
				WriteConstantValue(w, constant.Value, target);
				break;
			case ConditionalExpression conditional:
				w.Write("(CASE WHEN ");
				WriteBooleanOperand(w, conditional.Test, bindings);
				w.Write(" THEN ");
				WriteExpression(w, conditional.IfTrue, bindings);
				w.Write(" ELSE ");
				WriteExpression(w, conditional.IfFalse, bindings);
				w.Write(" END)");
				break;
			case MethodCallExpression methodCall:
				WriteMethodCall(w, methodCall, bindings, target);
				break;
			case ParameterExpression:
				throw new NotSupportedException("Parameter expressions must be accessed through member expressions.");
			default:
				throw new NotSupportedException($"Expression type '{expression.NodeType}' is not supported.");
		}
	}

	private void WriteBinary(SqlWriter w, BinaryExpression binary, Bindings bindings)
	{
		if (binary.NodeType == ExpressionType.Coalesce)
		{
			w.Write("COALESCE(");
			WriteExpression(w, binary.Left, bindings);
			w.Write(", ");
			WriteExpression(w, binary.Right, bindings);
			w.Write(')');
			return;
		}

		// Non-short-circuit & and | over booleans mean exactly the same thing in SQL, which has no evaluation-order
		// guarantee to lose.
		if (binary.NodeType is ExpressionType.AndAlso or ExpressionType.OrElse
			|| (binary.NodeType is ExpressionType.And or ExpressionType.Or && IsBooleanExpression(binary.Left)))
		{
			WriteLogical(w, binary, bindings);
			return;
		}

		if (binary.NodeType == ExpressionType.ExclusiveOr && IsBooleanExpression(binary.Left))
		{
			// SQL has no portable boolean XOR, and the operands are conditions, not values: (a OR b) AND NOT (a AND b).
			// Each operand is written twice; the second write copies the first, so its parameters are declared once.
			SqlFragment a = BooleanFragment(w, binary.Left, bindings);
			SqlFragment b = BooleanFragment(w, binary.Right, bindings);
			w.Write("((").Write(a).Write(" OR ").Write(b).Write(") AND NOT (").Write(a).Write(" AND ").Write(b).Write("))");
			return;
		}

		if (TryEvaluateConstant(binary, out object? evaluated))
		{
			if (evaluated is bool boolean)
			{
				w.Write(boolean ? AlwaysTrue : AlwaysFalse);
			}
			else
			{
				WriteConstantValue(w, evaluated, null);
			}

			return;
		}

		bool equality = binary.NodeType is ExpressionType.Equal or ExpressionType.NotEqual;

		// A data value's own operators (<, >, …) may mean anything: the comparison is written on its value property.
		if (!equality && binary.Method is not null
			&& (DataValues.ValuePropertyOf(binary.Left.Type) is not null ? binary.Left.Type
				: DataValues.ValuePropertyOf(binary.Right.Type) is not null ? binary.Right.Type
				: null) is { } valueType)
		{
			string valueProperty = DataValues.ValuePropertyOf(valueType)!;
			throw new NotSupportedException(
				$"'{binary}' uses an operator of the data value '{(Nullable.GetUnderlyingType(valueType) ?? valueType).Name}', " +
				$"which is not translated: compare its value property (x.{valueProperty} > y.{valueProperty}).");
		}

		// `e.Flag == true` / `e.Flag != false` against a boolean column: the dialect's boolean literal is written directly
		// rather than a parameter, so PostgreSQL gets TRUE/FALSE and not 1/0.
		if (equality && (TryWriteEnumNameComparison(w, binary, bindings) || TryWriteBooleanColumnComparison(w, binary, bindings)))
		{
			return;
		}

		string op = BinaryOperator(binary.NodeType);
		ColumnBinding? target = TryGetColumnBinding(binary.Left, bindings);
		SqlFragment left = Fragment(w, binary.Left, bindings);
		SqlFragment right = Fragment(w, binary.Right, bindings, target);

		switch (binary.NodeType)
		{
			case ExpressionType.ExclusiveOr:
				Definition.WriteBitwise(w, SqlBitwiseKind.ExclusiveOr, left, right);
				return;

			// C# compiles string + string to Add with string.Concat as its method; SQL's + is arithmetic.
			case ExpressionType.Add or ExpressionType.AddChecked when binary.Method?.DeclaringType == typeof(string):
				ThrowIfNotConcatenable(binary.Left);
				ThrowIfNotConcatenable(binary.Right);
				Definition.WriteConcat(w, left, right);
				return;
			case ExpressionType.Modulo:
				Definition.WriteModulo(w, left, right);
				return;
			case ExpressionType.And:
				Definition.WriteBitwise(w, SqlBitwiseKind.And, left, right);
				return;
			case ExpressionType.Or:
				Definition.WriteBitwise(w, SqlBitwiseKind.Or, left, right);
				return;
		}

		if (equality && (IsNullConstant(binary.Right) || IsNullConstant(binary.Left)))
		{
			w.Write('(').Write(IsNullConstant(binary.Right) ? left : right)
				.Write(binary.NodeType == ExpressionType.Equal ? " IS NULL)" : " IS NOT NULL)");
			return;
		}

		// Oracle reads '' as NULL: `col = ''` is never true there, while C# finds the empty strings. The dialect has no
		// empty string to find, so the NULL test is what matches.
		if (equality && Definition.EmptyStringIsNull && (IsEmptyStringConstant(binary.Right) || IsEmptyStringConstant(binary.Left)))
		{
			w.Write('(').Write(IsEmptyStringConstant(binary.Right) ? left : right)
				.Write(binary.NodeType == ExpressionType.Equal ? " IS NULL)" : " IS NOT NULL)");
			return;
		}

		// A nullable compiled-query argument may be bound to null at execution time; it then compares like a null
		// constant (IS NULL), which a plain `col = @p` would not do.
		if (equality && IsNullableArgumentSlot(binary.Left) != IsNullableArgumentSlot(binary.Right))
		{
			bool slotOnLeft = IsNullableArgumentSlot(binary.Left);
			WriteNullSafe(w, binary.NodeType, other: slotOnLeft ? right : left, value: slotOnLeft ? left : right);
			return;
		}

		if (equality && Options.NullSemantics == NullSemantics.CSharp && TryWriteNullAware(w, binary, left, right, bindings))
		{
			return;
		}

		w.Write('(').Write(left).Write(' ').Write(op).Write(' ').Write(right).Write(')');
	}

	private static string BinaryOperator(ExpressionType nodeType) => nodeType switch
	{
		ExpressionType.Equal => "=",
		ExpressionType.NotEqual => "<>",
		ExpressionType.GreaterThan => ">",
		ExpressionType.GreaterThanOrEqual => ">=",
		ExpressionType.LessThan => "<",
		ExpressionType.LessThanOrEqual => "<=",
		ExpressionType.AndAlso => "AND",
		ExpressionType.OrElse => "OR",
		ExpressionType.Add or ExpressionType.AddChecked => "+",
		ExpressionType.Subtract or ExpressionType.SubtractChecked => "-",
		ExpressionType.Multiply or ExpressionType.MultiplyChecked => "*",
		ExpressionType.Divide => "/",
		ExpressionType.Modulo => "%",

		// Non-boolean operands: these are genuine bitwise operators, as used by [Flags] enums.
		ExpressionType.And => "&",
		ExpressionType.Or => "|",
		ExpressionType.ExclusiveOr => string.Empty,
		_ => throw new NotSupportedException($"Binary operator '{nodeType}' is not supported.")
	};

	/// <summary>Writes an equality that also holds when both sides are NULL (and a difference that holds when one is).</summary>
	private static void WriteNullSafe(SqlWriter w, ExpressionType nodeType, SqlFragment other, SqlFragment value)
	{
		if (nodeType == ExpressionType.Equal)
		{
			w.Write("((").Write(other).Write(" = ").Write(value).Write(") OR (").Write(other).Write(" IS NULL AND ").Write(value).Write(" IS NULL))");
			return;
		}

		w.Write("((").Write(other).Write(" <> ").Write(value).Write(") OR (").Write(other).Write(" IS NULL AND ").Write(value)
			.Write(" IS NOT NULL) OR (").Write(other).Write(" IS NOT NULL AND ").Write(value).Write(" IS NULL))");
	}

	/// <summary>
	/// Writes a comparison of nullable columns so that NULL behaves as C# does. Only <c>&lt;&gt;</c> loses rows to
	/// three-valued logic between a nullable column and a value: <c>col = @p</c> already excludes NULL, as C# does.
	/// </summary>
	private static bool TryWriteNullAware(SqlWriter w, BinaryExpression binary, SqlFragment left, SqlFragment right, Bindings bindings)
	{
		bool leftNullable = IsNullableColumnOperand(binary.Left, bindings);
		bool rightNullable = IsNullableColumnOperand(binary.Right, bindings);

		if (leftNullable && rightNullable)
		{
			WriteNullSafe(w, binary.NodeType, left, right);
			return true;
		}

		if (binary.NodeType == ExpressionType.NotEqual && leftNullable != rightNullable)
		{
			SqlFragment nullable = leftNullable ? left : right;
			w.Write("((").Write(left).Write(" <> ").Write(right).Write(") OR ").Write(nullable).Write(" IS NULL)");
			return true;
		}

		return false;
	}

	/// <summary>
	/// Returns <see langword="true"/> when <paramref name="operand"/> reads a compiled-query argument slot that can be bound
	/// to <see langword="null"/>, as the generator recorded it (<see cref="DataQueryArgs.IsNullableSlot"/>).
	/// </summary>
	private static bool IsNullableArgumentSlot(Expression operand)
	{
		while (operand is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } convert)
		{
			operand = convert.Operand;
		}

		return operand is MemberExpression { Member: PropertyInfo property }
			&& DataQueryArgs.TryGetSlot(property, out int index)
			&& DataQueryArgs.IsNullableSlot(property, index);
	}

	/// <summary>
	/// Writes <c>e.Status.ToString() == "Active"</c> as a comparison of the enum column with the enum value the name
	/// denotes. A name that <see cref="Enum.ToString()"/> never returns makes the comparison false for every row.
	/// </summary>
	private bool TryWriteEnumNameComparison(SqlWriter w, BinaryExpression binary, Bindings bindings)
	{
		(Expression? call, Expression? other) = IsEnumToString(binary.Left) ? (binary.Left, binary.Right)
			: IsEnumToString(binary.Right) ? (binary.Right, binary.Left)
			: (null, null);

		if (call is not MethodCallExpression { Object: { } enumOperand }
			|| !TryEvaluateConstant(other!, out object? constant)
			|| constant is not string name)
		{
			return false;
		}

		bool equal = binary.NodeType == ExpressionType.Equal;
		Type enumType = Nullable.GetUnderlyingType(enumOperand.Type) ?? enumOperand.Type;
		bool csharpNull = Options.NullSemantics == NullSemantics.CSharp && Nullable.GetUnderlyingType(enumOperand.Type) is not null;

		// C# gives a null Nullable<T> the text "": under C# semantics that name matches exactly the NULL rows.
		if (csharpNull && name.Length == 0)
		{
			w.Write('(');
			WriteExpression(w, enumOperand, bindings);
			w.Write(equal ? " IS NULL)" : " IS NOT NULL)");
			return true;
		}

		if (!Enum.TryParse(enumType, name, ignoreCase: false, out object? value)
			|| !string.Equals(value.ToString(), name, StringComparison.Ordinal))
		{
			w.Write(equal ? AlwaysFalse : AlwaysTrue);
			return true;
		}

		SqlFragment column = Fragment(w, enumOperand, bindings);
		ColumnBinding? target = TryGetColumnBinding(enumOperand, bindings);
		if (csharpNull && !equal)
		{
			// A NULL enum's name is "", which differs from every other name: the NULL rows are kept.
			w.Write("((").Write(column).Write(" <> ");
			WriteConstantValue(w, value, target);
			w.Write(") OR ").Write(column).Write(" IS NULL)");
			return true;
		}

		w.Write('(').Write(column).Write(equal ? " = " : " <> ");
		WriteConstantValue(w, value, target);
		w.Write(')');
		return true;

		static bool IsEnumToString(Expression expression) =>
			expression is MethodCallExpression { Method.Name: "ToString", Arguments.Count: 0, Object: { } target }
			&& (Nullable.GetUnderlyingType(target.Type) ?? target.Type).IsEnum;
	}

	/// <summary>
	/// Writes a comparison between a boolean column and a boolean constant as a direct comparison against the dialect's
	/// boolean literal.
	/// </summary>
	private bool TryWriteBooleanColumnComparison(SqlWriter w, BinaryExpression binary, Bindings bindings)
	{
		(Expression columnSide, Expression constantSide) = (binary.Left, binary.Right);

		if (!IsBooleanExpression(columnSide) || !IsBooleanExpression(constantSide))
		{
			return false;
		}

		if (!TryResolveColumnReference(columnSide, bindings, out string? column))
		{
			(columnSide, constantSide) = (binary.Right, binary.Left);
			if (!TryResolveColumnReference(columnSide, bindings, out column))
			{
				return false;
			}
		}

		if (!TryEvaluateConstant(UnwrapToColumnAccess(constantSide), out object? value) || value is not bool expected)
		{
			return false;
		}

		bool matchTrue = binary.NodeType == ExpressionType.Equal ? expected : !expected;
		w.Write('(').Write(column).Write(" = ").Write(matchTrue ? Definition.TrueLiteral : Definition.FalseLiteral).Write(')');
		return true;
	}

	/// <summary>
	/// Determines whether an operand denotes a mapped column that can hold <c>NULL</c>. Only genuine entity columns resolve,
	/// so constants and closure captures answer <see langword="false"/>.
	/// </summary>
	private static bool IsNullableColumnOperand(Expression expression, Bindings bindings)
		=> TryGetColumnBinding(expression, bindings) is { IsNullable: true };

	/// <summary>
	/// Writes <c>&amp;&amp;</c>/<c>&amp;</c> as <c>AND</c> and <c>||</c>/<c>|</c> as <c>OR</c> over the flattened operand
	/// list: SQL guarantees no evaluation order, so the short-circuit distinction has nothing to preserve. Constant operands
	/// fold away; a single remaining operand keeps no parentheses of its own.
	/// </summary>
	private void WriteLogical(SqlWriter w, BinaryExpression binary, Bindings bindings)
	{
		bool isAnd = binary.NodeType is ExpressionType.AndAlso or ExpressionType.And;
		string absorbing = isAnd ? AlwaysFalse : AlwaysTrue;
		string neutral = isAnd ? AlwaysTrue : AlwaysFalse;
		var operands = new List<Expression>();
		CollectLogicalOperands(binary, binary.NodeType, operands);

		SqlWriter.Mark mark = w.Position;
		w.Write('(');
		int written = 0;
		foreach (Expression operand in operands)
		{
			if (TryEvaluateConstant(operand, out object? evaluated) && evaluated is bool boolean)
			{
				if (boolean != isAnd)
				{
					w.DiscardTo(mark);
					w.Write(absorbing);
					return;
				}

				continue;
			}

			SqlWriter.Mark before = w.Position;
			if (written > 0)
			{
				w.Write(isAnd ? " AND " : " OR ");
			}

			int start = w.Length;
			WriteBooleanOperand(w, operand, bindings);
			if (w.SpanEquals(start, absorbing))
			{
				w.DiscardTo(mark);
				w.Write(absorbing);
				return;
			}

			if (w.SpanEquals(start, neutral))
			{
				w.DiscardTo(before);
				continue;
			}

			written++;
		}

		switch (written)
		{
			case 0:
				w.DiscardTo(mark);
				w.Write(neutral);
				break;
			case 1:
				w.RemoveAt(mark.Length, 1);
				break;
			default:
				w.Write(')');
				break;
		}
	}

	private static void CollectLogicalOperands(Expression expression, ExpressionType nodeType, List<Expression> operands)
	{
		if (expression is BinaryExpression binary && binary.NodeType == nodeType)
		{
			CollectLogicalOperands(binary.Left, nodeType, operands);
			CollectLogicalOperands(binary.Right, nodeType, operands);
			return;
		}

		operands.Add(expression);
	}

	/// <summary>
	/// Writes an expression that must be a SQL condition: a bare boolean column or argument slot is compared with the
	/// dialect's true literal.
	/// </summary>
	private void WriteBooleanOperand(SqlWriter w, Expression expression, Bindings bindings)
	{
		Expression unwrapped = UnwrapToColumnAccess(expression);

		if (TryEvaluateConstant(unwrapped, out object? evaluated) && evaluated is bool boolean)
		{
			w.Write(boolean ? AlwaysTrue : AlwaysFalse);
			return;
		}

		if (DataQueryArgs.TryGetSlot(unwrapped, out int slot, out Type? slotType))
		{
			w.Write('(');
			WriteArgumentSlot(w, slot, slotType, null);
			w.Write(" = ").Write(Definition.TrueLiteral).Write(')');
			return;
		}

		if (IsBooleanExpression(unwrapped) && TryResolveColumnReference(unwrapped, bindings, out string? column))
		{
			w.Write('(').Write(column).Write(" = ").Write(Definition.TrueLiteral).Write(')');
			return;
		}

		WriteExpression(w, expression, bindings);
	}

	/// <summary>
	/// Strips the wrappers the C# compiler inserts around a column access in an expression tree: <c>Convert</c>,
	/// <c>ConvertChecked</c> and <c>Quote</c> nodes, <c>Nullable&lt;T&gt;.Value</c> reads, and
	/// <c>Nullable&lt;T&gt;.GetValueOrDefault()</c> calls with no fallback argument. A <c>bool?</c> column reaches a
	/// predicate in any of these shapes, and the boolean coercion must recognize every one of them.
	/// </summary>
	private static Expression UnwrapToColumnAccess(Expression expression)
	{
		while (true)
		{
			switch (expression)
			{
				case UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked or ExpressionType.Quote } unary:
					expression = unary.Operand;
					continue;

				case MemberExpression { Member.Name: "Value", Expression: { } inner }
					when Nullable.GetUnderlyingType(inner.Type) is not null:
					expression = inner;
					continue;

				case MethodCallExpression { Method.Name: "GetValueOrDefault", Arguments.Count: 0, Object: { } target }
					when Nullable.GetUnderlyingType(target.Type) is not null:
					expression = target;
					continue;

				default:
					return expression;
			}
		}
	}

	/// <summary>Determines whether an expression yields a boolean, ignoring nullability.</summary>
	private static bool IsBooleanExpression(Expression expression) =>
		(Nullable.GetUnderlyingType(expression.Type) ?? expression.Type) == typeof(bool);

	/// <summary>Returns whether an expression is the empty string known at translation time (not an argument slot).</summary>
	private static bool IsEmptyStringConstant(Expression expression) =>
		expression.Type == typeof(string)
		&& !DataQueryArgs.TryGetSlot(expression, out _, out _)
		&& TryEvaluateConstant(expression, out object? value)
		&& value is string { Length: 0 };

	/// <summary>Returns whether an expression is a null value known at translation time (not an argument slot).</summary>
	private static bool IsNullConstant(Expression expression) =>
		!DataQueryArgs.TryGetSlot(expression, out _, out _) && TryEvaluateConstant(expression, out object? value) && value is null;

	private void WriteUnary(SqlWriter w, UnaryExpression unary, Bindings bindings)
	{
		// !Nullable.HasValue → column IS NULL.
		if (unary.NodeType == ExpressionType.Not
			&& unary.Operand is MemberExpression { Member.Name: "HasValue" } hasValueMember
			&& hasValueMember.Expression is MemberExpression nullableInner
			&& Nullable.GetUnderlyingType(nullableInner.Type) != null)
		{
			w.Write('(');
			WriteExpression(w, nullableInner, bindings);
			w.Write(" IS NULL)");
			return;
		}

		// !p.BoolProperty → column = false literal, including bool? written as .Value, .GetValueOrDefault() or a (bool) cast.
		if (unary.NodeType == ExpressionType.Not
			&& IsBooleanExpression(unary.Operand)
			&& TryResolveColumnReference(unary.Operand, bindings, out string? boolColumn))
		{
			w.Write('(').Write(boolColumn).Write(" = ").Write(Definition.FalseLiteral).Write(')');
			return;
		}

		// A logical NOT over a composite predicate must negate a SQL condition, not a value: the operand goes through the
		// boolean coercion or `NOT [Flag]` reaches the server.
		if (unary.NodeType == ExpressionType.Not && IsBooleanExpression(unary.Operand))
		{
			w.Write("(NOT ");
			WriteBooleanOperand(w, unary.Operand, bindings);
			w.Write(')');
			return;
		}

		switch (unary.NodeType)
		{
			// A bitwise complement on an integer arrives as Not as well; SQL spells it the same way.
			case ExpressionType.Not:
				w.Write("(NOT ");
				WriteExpression(w, unary.Operand, bindings);
				w.Write(')');
				break;
			case ExpressionType.Negate or ExpressionType.NegateChecked:
				w.Write("(-");
				WriteExpression(w, unary.Operand, bindings);
				w.Write(')');
				break;
			case ExpressionType.UnaryPlus or ExpressionType.Convert or ExpressionType.ConvertChecked or ExpressionType.Quote:
				WriteExpression(w, unary.Operand, bindings);
				break;
			default:
				throw new NotSupportedException($"Unary operator '{unary.NodeType}' is not supported.");
		}
	}

	private void WriteMember(SqlWriter w, MemberExpression member, Bindings bindings, ColumnBinding? target)
	{
		// Nullable<T>.HasValue → column IS NOT NULL.
		if (member.Member.Name == "HasValue"
			&& member.Expression is MemberExpression nullableMember
			&& Nullable.GetUnderlyingType(nullableMember.Type) != null)
		{
			w.Write('(');
			WriteExpression(w, nullableMember, bindings);
			w.Write(" IS NOT NULL)");
			return;
		}

		// Nullable<T>.Value → the column itself.
		if (member.Member.Name == "Value"
			&& member.Expression is MemberExpression nullableValueMember
			&& Nullable.GetUnderlyingType(nullableValueMember.Type) != null)
		{
			WriteExpression(w, nullableValueMember, bindings);
			return;
		}

		// A data value's value property (o.Id.Value) is the column or argument itself: both hold the primitive.
		if (member.Expression is { } owner
			&& ContainsParameter(owner)
			&& string.Equals(DataValues.ValuePropertyOf(owner.Type), member.Member.Name, StringComparison.Ordinal))
		{
			WriteExpression(w, owner, bindings);
			return;
		}

		if (member.Member.Name == "Length" && member.Expression?.Type == typeof(string))
		{
			Definition.WriteLength(w, Fragment(w, member.Expression, bindings));
			return;
		}

		// Date/time components: p.Created.Year, p.Created.Date, ... For a DateTime? column the compiler emits
		// p.Created.Value.Year; the Nullable<T>.Value unwrap above has already collapsed the inner node.
		if (member.Expression is not null
			&& IsDateTimeLike(member.Expression.Type)
			&& TryMapDateMember(member.Member.Name, out SqlDatePart datePart, out bool isTruncation))
		{
			SqlFragment operand = Fragment(w, member.Expression, bindings);
			if (isTruncation)
			{
				Definition.WriteDateTruncate(w, operand);
			}
			else
			{
				Definition.WriteDatePart(w, datePart, operand);
			}

			return;
		}

		if (member.Expression is ParameterExpression)
		{
			w.Write(ResolveMemberColumn(member, bindings));
			return;
		}

		if (ContainsParameter(member))
		{
			throw new NotSupportedException($"The member '{member}' is not a column of the query nor a value known before it runs.");
		}

		WriteConstantValue(w, ExtractConstantValue(member), target);
	}

	/// <summary>
	/// Throws when a concatenated operand's SQL text would differ from its C# text: SQL formats booleans, dates,
	/// floating-point numbers, decimals, GUIDs and enums differently from <see cref="object.ToString"/>.
	/// </summary>
	private static void ThrowIfNotConcatenable(Expression operand)
	{
		Expression value = operand is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } convert
			&& operand.Type == typeof(object)
				? convert.Operand
				: operand;
		Type type = Nullable.GetUnderlyingType(value.Type) ?? value.Type;
		bool exact = type == typeof(string) || type == typeof(char)
			|| (type.IsPrimitive && !type.IsEnum && type != typeof(bool) && type != typeof(float) && type != typeof(double)
				&& type != typeof(IntPtr) && type != typeof(UIntPtr));
		if (!exact)
		{
			throw new NotSupportedException(
				$"Concatenating a {type.Name} is not supported: SQL formats it differently from C#. Format it in C# first " +
				"or compare the value itself.");
		}
	}
}
