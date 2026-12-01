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
using System.Globalization;
using System.Linq.Expressions;

using Bindings = System.Collections.Generic.IReadOnlyDictionary<System.Linq.Expressions.ParameterExpression, System.Data.TableBinding>;

namespace System.Data;

public partial class DataSqlBuilder
{
	private void WriteMethodCall(SqlWriter w, MethodCallExpression methodCall, Bindings bindings, ColumnBinding? target)
	{
		string methodName = methodCall.Method.Name;

		if (methodName == "Contains" && methodCall.Method.DeclaringType != typeof(string))
		{
			(Expression collection, Expression item) = GetCollectionContainsOperands(methodCall);
			WriteSetMembership(w, item, collection, tableTypeName: null, requireProviderBinding: false, bindings);
			return;
		}

		if (methodCall.Method.DeclaringType == typeof(string))
		{
			WriteStringMethod(w, methodCall, bindings);
			return;
		}

		// Equals on non-string types (object.Equals, Guid.Equals, ...).
		if (methodName == "Equals" && methodCall.Object != null && methodCall.Arguments.Count == 1)
		{
			w.Write('(');
			WriteExpression(w, methodCall.Object, bindings);
			w.Write(" = ");
			WriteExpression(w, methodCall.Arguments[0], bindings);
			w.Write(')');
			return;
		}

		if (methodName == "GetValueOrDefault"
			&& methodCall.Object is MemberExpression nullableMember
			&& Nullable.GetUnderlyingType(nullableMember.Type) != null)
		{
			if (methodCall.Arguments.Count == 1)
			{
				w.Write("COALESCE(");
				WriteExpression(w, nullableMember, bindings);
				w.Write(", ");
				WriteExpression(w, methodCall.Arguments[0], bindings);
				w.Write(')');
			}
			else
			{
				WriteExpression(w, nullableMember, bindings);
			}

			return;
		}

		// DataFunctions markers: values the database computes when the statement runs.
		if (methodCall.Method.DeclaringType == typeof(DataFunctions))
		{
			Definition.WriteUtcNow(w);
			return;
		}

		// SqlFunctions markers: predicate constructs first, then the aggregates. None of these is named "Contains", so the
		// collection-Contains dispatch above cannot claim them, and constant folding leaves them alone because their first
		// argument is a column.
		if (methodCall.Method.DeclaringType == typeof(SqlFunctions))
		{
			switch (methodName)
			{
				case "Like":
					WriteLikeMarker(w, methodCall, bindings, negated: false);
					return;
				case "NotLike":
					WriteLikeMarker(w, methodCall, bindings, negated: true);
					return;
				case "Between":
					WriteBetweenMarker(w, methodCall, bindings);
					return;
				case "In" or "InTable" or "InArray":
					WriteInMarker(w, methodCall, bindings);
					return;
				case "Exists":
					WriteExistsMarker(w, methodCall);
					return;
				case "Scalar":
					WriteScalarMarker(w, methodCall, bindings);
					return;
				default:
					WriteSqlAggregate(w, methodCall, bindings);
					return;
			}
		}

		// Enum.ToString() is the enum's name. A text column (ColumnAttribute.TypeName) stores that name; a numeric column
		// stores the number, whose text is not the name — outside `== "Name"` that has no exact form.
		if (methodName == "ToString"
			&& methodCall.Object != null
			&& methodCall.Arguments.Count == 0
			&& methodCall.Object.Type is { } objectType
			&& (Nullable.GetUnderlyingType(objectType) ?? objectType).IsEnum)
		{
			if (!IsStringSqlType(TryGetColumnBinding(methodCall.Object, bindings)?.SqlTypeName))
			{
				throw new NotSupportedException(
					"enum.ToString() over a numeric column is translated only compared with a constant name " +
					"(e.Status.ToString() == \"Active\"); compare the enum value instead.");
			}

			WriteExpression(w, methodCall.Object, bindings, target);
			return;
		}

		// Date arithmetic: p.Created.AddDays(7), p.Created.AddMonths(-1), ...
		if (methodCall.Object is not null
			&& methodCall.Arguments.Count == 1
			&& IsDateTimeLike(methodCall.Object.Type)
			&& TryMapDateAdd(methodName, out SqlDateInterval interval))
		{
			Definition.WriteDateAdd(w, interval, Fragment(w, methodCall.Object, bindings), Fragment(w, methodCall.Arguments[0], bindings));
			return;
		}

		if (methodCall.Method.DeclaringType == typeof(Math) && TryWriteMathCall(w, methodCall, bindings))
		{
			return;
		}

		throw new NotSupportedException($"Method '{methodCall.Method.DeclaringType?.Name}.{methodName}' is not supported.");
	}

	private void WriteStringMethod(SqlWriter w, MethodCallExpression methodCall, Bindings bindings)
	{
		switch (methodCall.Method.Name)
		{
			case "Contains":
				WriteStringMatch(w, methodCall, SqlLikeKind.Contains, bindings);
				return;
			case "StartsWith":
				WriteStringMatch(w, methodCall, SqlLikeKind.StartsWith, bindings);
				return;
			case "EndsWith":
				WriteStringMatch(w, methodCall, SqlLikeKind.EndsWith, bindings);
				return;
			case "Equals":
				WriteStringEquals(w, methodCall, bindings);
				return;
			case "ToLower" or "ToLowerInvariant":
				w.Write("LOWER(");
				WriteExpression(w, methodCall.Object!, bindings);
				w.Write(')');
				return;
			case "ToUpper" or "ToUpperInvariant":
				w.Write("UPPER(");
				WriteExpression(w, methodCall.Object!, bindings);
				w.Write(')');
				return;
			case "Trim":
				WriteTrimCall(w, methodCall, SqlTrimKind.Both, bindings);
				return;
			case "TrimStart":
				WriteTrimCall(w, methodCall, SqlTrimKind.Start, bindings);
				return;
			case "TrimEnd":
				WriteTrimCall(w, methodCall, SqlTrimKind.End, bindings);
				return;
			case "Substring":
				// C#'s 0-based start becomes SQL's 1-based start.
				Definition.WriteSubstring(
					w,
					Fragment(w, methodCall.Object!, bindings),
					w.Defer(x =>
					{
						WriteExpression(x, methodCall.Arguments[0], bindings);
						x.Write(" + 1");
					}),
					methodCall.Arguments.Count == 2 ? Fragment(w, methodCall.Arguments[1], bindings) : null);
				return;
			case "Replace":
				w.Write("REPLACE(");
				WriteExpression(w, methodCall.Object!, bindings);
				w.Write(", ");
				WriteExpression(w, methodCall.Arguments[0], bindings);
				w.Write(", ");
				WriteExpression(w, methodCall.Arguments[1], bindings);
				w.Write(')');
				return;
			case "IndexOf" when methodCall.Arguments.Any(argument => argument.Type == typeof(int)):
				throw new NotSupportedException("string.IndexOf with a start index or a count is not supported: SQL has no exact equivalent.");
			case "IndexOf":
				WriteIndexOfCall(w, methodCall, bindings);
				return;
			case "Concat":
				WriteConcatCall(w, methodCall, bindings);
				return;
			case "IsNullOrEmpty" when Definition.EmptyStringIsNull:
				w.Write('(');
				WriteExpression(w, methodCall.Arguments[0], bindings);
				w.Write(" IS NULL)");
				return;
			case "IsNullOrEmpty":
			{
				SqlFragment column = Fragment(w, methodCall.Arguments[0], bindings);
				w.Write('(').Write(column).Write(" IS NULL OR ").Write(column).Write(" = '')");
				return;
			}

			case "IsNullOrWhiteSpace":
			{
				SqlFragment column = Fragment(w, methodCall.Arguments[0], bindings);
				w.Write('(').Write(column).Write(" IS NULL OR ");
				Definition.WriteTrim(w, SqlTrimKind.Both, column, null, 0);

				// On Oracle a trimmed blank string is '', which is NULL.
				w.Write(Definition.EmptyStringIsNull ? " IS NULL)" : " = '')");
				return;
			}

			default:
				throw new NotSupportedException($"String method '{methodCall.Method.Name}' is not supported.");
		}
	}

	/// <summary>
	/// Writes <see cref="string.Contains(string)"/>, <see cref="string.StartsWith(string)"/> and
	/// <see cref="string.EndsWith(string)"/>, with an optional <see cref="StringComparison"/>. The builder prepares both
	/// parameters the dialect may want (the escaped <c>LIKE</c> pattern, and the raw text); a parameter is declared only when
	/// the dialect writes it.
	/// </summary>
	private void WriteStringMatch(SqlWriter w, MethodCallExpression call, SqlLikeKind kind, Bindings bindings)
	{
		(Expression columnExpression, Expression valueExpression) = GetStringMethodOperands(call);
		StringComparison? comparison = ExtractStringComparisonArgument(call);
		if (Definition.EmptyStringIsNull && IsEmptyStringConstant(valueExpression))
		{
			// Every string contains, starts and ends with "": the test holds for any non-null string, and '' is NULL here.
			w.Write('(');
			WriteExpression(w, columnExpression, bindings);
			w.Write(" IS NOT NULL)");
			return;
		}

		SqlFragment operand = Fragment(w, columnExpression, bindings);
		SqlDialectDefinition definition = Definition;
		Func<string, string> wrap = kind switch
		{
			SqlLikeKind.StartsWith => text => $"{definition.EscapeLikePattern(text)}%",
			SqlLikeKind.EndsWith => text => $"%{definition.EscapeLikePattern(text)}",
			_ => text => $"%{definition.EscapeLikePattern(text)}%",
		};
		ColumnBinding? matched = TryGetColumnBinding(columnExpression, bindings);
		SqlFragment pattern = w.Defer(x => WritePatternParameter(x, valueExpression, wrap, matched));
		SqlFragment value = w.Defer(x => WritePatternParameter(x, valueExpression, static text => text, matched));
		Definition.WriteLike(w, kind, comparison, operand, pattern, value);
	}

	/// <summary>
	/// Writes the parameter carrying a matched text. <paramref name="pattern"/> builds the final value from the raw text; it
	/// is applied now to a constant, and at execution time to a compiled-query argument.
	/// </summary>
	private static void WritePatternParameter(SqlWriter w, Expression valueExpr, Func<string, string> pattern, ColumnBinding? column)
	{
		if (DataQueryArgs.TryGetSlot(valueExpr, out int slot, out _))
		{
			w.WriteParameter(name => new SqlParameter
			{
				Name = name,
				Type = typeof(string),
				DbType = column is { IsAnsi: true } ? DbType.AnsiString : null,
				ArgumentIndex = slot,
				ArgumentTransform = arguments => pattern(arguments[slot]?.ToString() ?? string.Empty),
			});
			return;
		}

		object? value = ExtractConstantValue(valueExpr);
		w.Write(w.AddParameter(new SqlParameter { Name = w.NextParameterName, Value = pattern(value?.ToString() ?? string.Empty), DbType = column is { IsAnsi: true } ? DbType.AnsiString : null }));
	}

	/// <summary>Writes <see cref="string.Equals(string)"/>, instance or static, with an optional <see cref="StringComparison"/>.</summary>
	private void WriteStringEquals(SqlWriter w, MethodCallExpression methodCall, Bindings bindings)
	{
		bool caseInsensitive = IsCaseInsensitive(ExtractStringComparisonArgument(methodCall));
		(Expression leftExpr, Expression rightExpr) = methodCall.Object != null
			? (methodCall.Object, methodCall.Arguments[0])
			: (methodCall.Arguments[0], methodCall.Arguments[1]);

		if (IsNullConstant(rightExpr) || IsNullConstant(leftExpr))
		{
			w.Write('(');
			WriteExpression(w, IsNullConstant(rightExpr) ? leftExpr : rightExpr, bindings);
			w.Write(" IS NULL)");
			return;
		}

		if (Definition.EmptyStringIsNull && (IsEmptyStringConstant(rightExpr) || IsEmptyStringConstant(leftExpr)))
		{
			w.Write('(');
			WriteExpression(w, IsEmptyStringConstant(rightExpr) ? leftExpr : rightExpr, bindings);
			w.Write(" IS NULL)");
			return;
		}

		w.Write(caseInsensitive ? "(LOWER(" : "(");
		WriteExpression(w, leftExpr, bindings);
		w.Write(caseInsensitive ? ") = LOWER(" : " = ");
		WriteExpression(w, rightExpr, bindings);
		w.Write(caseInsensitive ? "))" : ")");
	}

	private void WriteTrimCall(SqlWriter w, MethodCallExpression methodCall, SqlTrimKind kind, Bindings bindings)
	{
		SqlFragment column = Fragment(w, methodCall.Object!, bindings);
		string? characters = ExtractTrimCharacters(methodCall);
		if (string.IsNullOrEmpty(characters))
		{
			Definition.WriteTrim(w, kind, column, null, 0);
			return;
		}

		SqlFragment set = w.Defer(x => x.WriteParameter(name => new SqlParameter { Name = name, Value = characters }));
		Definition.WriteTrim(w, kind, column, set, characters.Length);
	}

	/// <summary>
	/// Reads the characters of <c>Trim(chars)</c>, <c>TrimStart(chars)</c> or <c>TrimEnd(chars)</c> as one string, or
	/// <see langword="null"/> when the call trims white space.
	/// </summary>
	private static string? ExtractTrimCharacters(MethodCallExpression methodCall)
	{
		if (methodCall.Arguments.Count == 0)
		{
			return null;
		}

		if (!TryEvaluateConstant(methodCall.Arguments[0], out object? value))
		{
			throw new NotSupportedException($"The characters of string.{methodCall.Method.Name} must not be read from a row.");
		}

		return value switch
		{
			null => null,
			char single => single.ToString(),
			char[] set => new string(set),
			_ => throw new NotSupportedException($"string.{methodCall.Method.Name}({value.GetType().Name}) is not supported.")
		};
	}

	private void WriteIndexOfCall(SqlWriter w, MethodCallExpression methodCall, Bindings bindings)
	{
		if (IsEmptyStringConstant(methodCall.Arguments[0]))
		{
			// C# finds "" at index 0 of every string; the SQL search functions disagree (0, 1 or NULL) on an empty search text.
			w.Write('0');
			return;
		}

		SqlFragment column = Fragment(w, methodCall.Object!, bindings);
		SqlFragment search = Fragment(w, methodCall.Arguments[0], bindings);
		if (IsCaseInsensitive(ExtractStringComparisonArgument(methodCall)))
		{
			column = Lower(w, column);
			search = Lower(w, search);
		}

		Definition.WriteIndexOf(w, column, search);

		static SqlFragment Lower(SqlWriter w, SqlFragment inner) => w.Defer(x => x.Write("LOWER(").Write(inner).Write(')'));
	}

	/// <summary>
	/// Writes <see cref="string.Concat(string, string)"/> (and string interpolation over strings) through
	/// <see cref="SqlDialectDefinition.WriteConcat"/>, pairwise, so every dialect concatenates with the C# meaning.
	/// </summary>
	private void WriteConcatCall(SqlWriter w, MethodCallExpression methodCall, Bindings bindings)
	{
		IEnumerable<Expression> operands = methodCall.Arguments.SelectMany(argument =>
			argument is NewArrayExpression array ? array.Expressions : [argument]);

		SqlFragment? accumulated = null;
		foreach (Expression operand in operands)
		{
			ThrowIfNotConcatenable(operand);
			SqlFragment next = Fragment(w, operand, bindings);
			if (accumulated is not SqlFragment previous)
			{
				accumulated = next;
				continue;
			}

			accumulated = w.Defer(x => Definition.WriteConcat(x, previous, next));
		}

		if (accumulated is SqlFragment result)
		{
			w.Write(result);
		}
		else
		{
			w.Write("''");
		}
	}

	/// <summary>Determines whether a type is a date/time type whose components can be extracted in SQL.</summary>
	private static bool IsDateTimeLike(Type type)
	{
		Type underlying = Nullable.GetUnderlyingType(type) ?? type;
		return underlying == typeof(DateTime)
			|| underlying == typeof(DateTimeOffset)
			|| underlying == typeof(DateOnly);
	}

	private static bool TryMapDateMember(string memberName, out SqlDatePart part, out bool isTruncation)
	{
		isTruncation = memberName == "Date";
		part = default;

		if (isTruncation)
		{
			return true;
		}

		switch (memberName)
		{
			case "Year": part = SqlDatePart.Year; return true;
			case "Month": part = SqlDatePart.Month; return true;
			case "Day": part = SqlDatePart.Day; return true;
			case "Hour": part = SqlDatePart.Hour; return true;
			case "Minute": part = SqlDatePart.Minute; return true;
			case "Second": part = SqlDatePart.Second; return true;
			case "Millisecond": part = SqlDatePart.Millisecond; return true;
			case "DayOfYear": part = SqlDatePart.DayOfYear; return true;
			case "DayOfWeek": part = SqlDatePart.DayOfWeek; return true;
			default: return false;
		}
	}

	private static bool TryMapDateAdd(string methodName, out SqlDateInterval interval)
	{
		switch (methodName)
		{
			case "AddYears": interval = SqlDateInterval.Year; return true;
			case "AddMonths": interval = SqlDateInterval.Month; return true;
			case "AddDays": interval = SqlDateInterval.Day; return true;
			case "AddHours": interval = SqlDateInterval.Hour; return true;
			case "AddMinutes": interval = SqlDateInterval.Minute; return true;
			case "AddSeconds": interval = SqlDateInterval.Second; return true;
			case "AddMilliseconds": interval = SqlDateInterval.Millisecond; return true;
			default: interval = default; return false;
		}
	}

	/// <summary>Writes the <see cref="Math"/> methods that map one-to-one onto standard SQL functions.</summary>
	private bool TryWriteMathCall(SqlWriter w, MethodCallExpression methodCall, Bindings bindings)
	{
		string name = methodCall.Method.Name;
		if (name == "Round")
		{
			WriteRound(w, methodCall, bindings);
			return true;
		}

		bool known = name is "Abs" or "Ceiling" or "Floor" or "Sqrt" or "Pow" or "Exp" or "Log10" or "Sign"
			|| (name == "Log" && methodCall.Arguments.Count == 1);
		if (!known || methodCall.Arguments.Count is not (1 or 2))
		{
			return false;
		}

		var arguments = new List<SqlFragment>(methodCall.Arguments.Count);
		foreach (Expression argument in methodCall.Arguments)
		{
			arguments.Add(Fragment(w, argument, bindings));
		}

		Definition.WriteMathFunction(w, name, arguments);
		return true;
	}

	/// <summary>
	/// Writes <see cref="Math.Round(decimal, MidpointRounding)"/> and <see cref="Math.Round(decimal, int, MidpointRounding)"/>
	/// with <see cref="MidpointRounding.AwayFromZero"/>, which is how SQL's <c>ROUND</c> rounds. Every other form throws:
	/// C# rounds half to even by default.
	/// </summary>
	private void WriteRound(SqlWriter w, MethodCallExpression methodCall, Bindings bindings)
	{
		Expression? mode = methodCall.Arguments.FirstOrDefault(argument => argument.Type == typeof(MidpointRounding));
		if (mode is null
			|| !TryEvaluateConstant(mode, out object? rounding)
			|| rounding is not MidpointRounding.AwayFromZero)
		{
			throw new NotSupportedException(
				"Math.Round is translated only with MidpointRounding.AwayFromZero, which is how SQL's ROUND rounds; " +
				"C# rounds half to even by default. Use Math.Round(x, MidpointRounding.AwayFromZero) or Math.Round(x, digits, MidpointRounding.AwayFromZero).");
		}

		// ROUND rounds half away from zero on exact numerics only: floating-point ROUND is half-to-even on MySQL and Oracle,
		// and PostgreSQL has no round(double precision, integer).
		if ((Nullable.GetUnderlyingType(methodCall.Arguments[0].Type) ?? methodCall.Arguments[0].Type) != typeof(decimal))
		{
			throw new NotSupportedException(
				"Math.Round is translated for decimal values only: databases round floating-point values differently.");
		}

		// T-SQL's ROUND requires the precision argument; every other dialect defaults it to 0 anyway.
		SqlFragment[] arguments =
		[
			Fragment(w, methodCall.Arguments[0], bindings),
			methodCall.Arguments.Count == 3 ? Fragment(w, methodCall.Arguments[1], bindings) : w.Literal("0"),
		];
		Definition.WriteMathFunction(w, "Round", arguments);
	}

	/// <summary>The primitive of a data value; any other value as is.</summary>
	private static object? Primitive(object? value) =>
		value is not null && DataValues.TryUnwrap(value, out object? primitive) ? primitive : value;

	/// <summary>
	/// Writes every set-membership form: <c>Contains</c>, <see cref="SqlFunctions.In{T}"/>, <see cref="SqlFunctions.InTable{T}"/>
	/// and <see cref="SqlFunctions.InArray{T}"/>. SQL never finds NULL in an <c>IN</c> list (NULL = NULL is unknown), while a
	/// C# collection holding null contains a null item: the null is tested with <c>IS NULL</c>, like a null constant.
	/// </summary>
	private void WriteSetMembership(
		SqlWriter w,
		Expression itemExpr,
		Expression collectionExpr,
		string? tableTypeName,
		bool requireProviderBinding,
		Bindings bindings)
	{
		Expression unwrappedItem = UnwrapToColumnAccess(itemExpr);
		if (!IsEntityMemberExpression(unwrappedItem))
		{
			throw new NotSupportedException("Collection Contains expects an entity member as the item expression.");
		}

		SqlFragment column = Fragment(w, unwrappedItem, bindings);
		ColumnBinding? targetColumn = TryGetColumnBinding(unwrappedItem, bindings);
		IReadOnlyList<object?> values = ExtractCollectionValues(collectionExpr);

		// Where '' is NULL, an empty string in the set is found the way a null is: with IS NULL.
		// A data value holding '' is tested on its primitive.
		bool emptyIsNull = Definition.EmptyStringIsNull;
		bool hasNull = values.Any(value => value is null || (emptyIsNull && Primitive(value) is string { Length: 0 }));
		if (hasNull)
		{
			values = [.. values.Where(value => value is not null && !(emptyIsNull && Primitive(value) is string { Length: 0 }))];
		}

		if (values.Count == 0)
		{
			_ = hasNull
				? w.Write('(').Write(column).Write(" IS NULL)")
				: w.Write(AlwaysFalse);
			return;
		}

		Type elementType = Nullable.GetUnderlyingType(unwrappedItem.Type) ?? unwrappedItem.Type;
		if (DataValues.TryGetPrimitiveType(elementType, out Type? primitiveType))
		{
			// The column holds the primitive: a table type or an array is resolved by it.
			elementType = primitiveType;
		}

		var set = new SqlValueSet(values, elementType, tableTypeName, requireProviderBinding, (name, value) => CreateSqlParameter(name, value, targetColumn));
		if (!hasNull)
		{
			Definition.WriteCollectionMembership(w, column, set, Options);
			return;
		}

		w.Write('(');
		Definition.WriteCollectionMembership(w, column, set, Options);
		w.Write(" OR ").Write(column).Write(" IS NULL)");
	}

	private static (Expression Collection, Expression Item) GetCollectionContainsOperands(MethodCallExpression methodCall)
	{
		if (methodCall.Object != null && methodCall.Arguments.Count == 1)
		{
			return (methodCall.Object, methodCall.Arguments[0]);
		}

		if (methodCall.Object == null && methodCall.Arguments.Count == 2)
		{
			return (methodCall.Arguments[0], methodCall.Arguments[1]);
		}

		// C# 14 binds array.Contains(x) to MemoryExtensions.Contains(ReadOnlySpan<T>, T, IEqualityComparer<T>? = null) when T
		// is not IEquatable<T> (enums, Nullable<T>): the default comparer is the equality SQL applies.
		if (methodCall.Object == null
			&& methodCall.Arguments.Count == 3
			&& methodCall.Arguments[2] is ConstantExpression { Value: null })
		{
			return (methodCall.Arguments[0], methodCall.Arguments[1]);
		}

		throw new NotSupportedException("Unsupported Contains signature for collection translation.");
	}

	/// <summary>Gets the column and value expressions of a string method, whichever side the entity member is on.</summary>
	private static (Expression ColumnExpression, Expression ValueExpression) GetStringMethodOperands(MethodCallExpression methodCall)
	{
		Expression objectExpr = methodCall.Object ?? throw new NotSupportedException("String methods must be instance calls.");
		Expression argumentExpr = methodCall.Arguments[0];

		Expression unwrappedObject = UnwrapConversion(objectExpr);
		Expression unwrappedArgument = UnwrapConversion(argumentExpr);

		if (IsEntityMemberExpression(unwrappedObject))
		{
			return (unwrappedObject, argumentExpr);
		}

		if (IsEntityMemberExpression(unwrappedArgument))
		{
			// "abc".Contains(o.Name) searches the constant for the column: swapping the operands would search the column for
			// the constant, the opposite test. SQL has no portable way to write it with the C# meaning.
			throw new NotSupportedException(
				$"'{methodCall}' tests a constant against a column: the column is the searched text. Write the test on the " +
				$"column ({unwrappedArgument}.{methodCall.Method.Name}(…)) or use SqlFunctions.Like.");
		}

		return (objectExpr, argumentExpr);
	}

	/// <summary>Writes <see cref="SqlFunctions.Like(string, string)"/> and its overloads.</summary>
	private void WriteLikeMarker(SqlWriter w, MethodCallExpression methodCall, Bindings bindings, bool negated)
	{
		w.Write('(');
		WriteExpression(w, methodCall.Arguments[0], bindings);
		w.Write(negated ? " NOT LIKE " : " LIKE ");
		object? pattern = ExtractConstantValue(methodCall.Arguments[1]);
		w.Write(w.AddParameter(new SqlParameter { Name = w.NextParameterName, Value = pattern, DbType = TryGetColumnBinding(methodCall.Arguments[0], bindings) is { IsAnsi: true } ? DbType.AnsiString : null }));

		if (methodCall.Arguments.Count == 3)
		{
			object? escape = ExtractConstantValue(methodCall.Arguments[2]);
			string escapeText = escape?.ToString() ?? string.Empty;

			if (escapeText.Length != 1)
			{
				throw new NotSupportedException("SqlFunctions.Like requires a single-character escape sequence.");
			}

			// The escape character is a SQL literal rather than a parameter because no dialect accepts a parameter after
			// ESCAPE. It is validated to one character and escaped as the dialect's literals require.
			w.Write(" ESCAPE '").Write(Definition.EscapeStringLiteral(escapeText)).Write('\'');
		}

		w.Write(')');
	}

	/// <summary>Writes <see cref="SqlFunctions.Between{T}"/> as a SQL <c>BETWEEN</c> predicate.</summary>
	private void WriteBetweenMarker(SqlWriter w, MethodCallExpression methodCall, Bindings bindings)
	{
		ColumnBinding? targetColumn = TryGetColumnBinding(methodCall.Arguments[0], bindings);
		w.Write('(');
		WriteExpression(w, methodCall.Arguments[0], bindings);
		w.Write(" BETWEEN ");
		WriteExpression(w, methodCall.Arguments[1], bindings, targetColumn);
		w.Write(" AND ");
		WriteExpression(w, methodCall.Arguments[2], bindings, targetColumn);
		w.Write(')');
	}

	/// <summary>Writes <see cref="SqlFunctions.In{T}"/>, <see cref="SqlFunctions.InTable{T}"/> and <see cref="SqlFunctions.InArray{T}"/>.</summary>
	private void WriteInMarker(SqlWriter w, MethodCallExpression methodCall, Bindings bindings)
	{
		string methodName = methodCall.Method.Name;
		string? tableTypeName = methodName == "InTable"
			? ExtractConstantValue(methodCall.Arguments[2])?.ToString()
			: null;

		if (methodName == "InTable" && string.IsNullOrWhiteSpace(tableTypeName))
		{
			throw new NotSupportedException("SqlFunctions.InTable requires a constant, non-empty user-defined table type name.");
		}

		WriteSetMembership(
			w,
			methodCall.Arguments[0],
			methodCall.Arguments[1],
			tableTypeName,
			requireProviderBinding: methodName is "InTable" or "InArray",
			bindings);
	}

	/// <summary>Writes <see cref="SqlFunctions.Exists(string)"/> as a SQL <c>EXISTS</c> predicate.</summary>
	private static void WriteExistsMarker(SqlWriter w, MethodCallExpression methodCall)
	{
		// The text is written into the SQL as is: only a literal in the query can be trusted not to come from input.
		if (methodCall.Arguments[0] is not ConstantExpression)
		{
			throw new NotSupportedException(
				"SqlFunctions.Exists requires a string literal: its text is written into the SQL as is. " +
				"Use a query source (DataQuerySource.Subquery) for a value computed at run time.");
		}

		if (ExtractConstantValue(methodCall.Arguments[0]) is not string subquery
			|| string.IsNullOrWhiteSpace(subquery))
		{
			throw new NotSupportedException("SqlFunctions.Exists requires a constant, non-empty subquery.");
		}

		w.Write("EXISTS (").Write(subquery).Write(')');
	}

	/// <summary>Writes <see cref="SqlFunctions.Scalar{TData, T}"/>: the subquery, built into this statement, or the fallback.</summary>
	private void WriteScalarMarker(SqlWriter w, MethodCallExpression methodCall, Bindings bindings)
	{
		if (ExtractConstantValue(methodCall.Arguments[0]) is not IDataQuery subquery)
		{
			throw new NotSupportedException("SqlFunctions.Scalar requires a query known before the outer query runs.");
		}

		w.Write("COALESCE((");
		_ = subquery.Accept(new SubqueryWriter(this, w));
		w.Write("), ");
		WriteExpression(w, methodCall.Arguments[1], bindings);
		w.Write(')');
	}

	// Writes a subquery of any data and result into the statement being built.
	private sealed class SubqueryWriter(DataSqlBuilder builder, SqlWriter writer) : IDataQueryVisitor<bool>
	{
		public bool Visit<TData, TResult>(IDataQuery<TData, TResult> query)
			where TData : class
		{
			builder.WriteSelectInto(query, writer);
			return true;
		}
	}

	/// <summary>
	/// Whether the query aggregates its rows without a GROUP BY: a HAVING, or an aggregate marker in the selector, folds every
	/// matching row into one. Its rows are then not the table's: counting them needs the statement as a derived table.
	/// </summary>
	internal static bool AggregatesWithoutGroupBy<TEntity, TResult>(IDataQuery<TEntity, TResult> query)
		where TEntity : class =>
		query.GroupBy.Count == 0 && (query.Having is not null || AggregateFinder.Contains(query.Selector.Body));

	/// <summary>Finds a <see cref="SqlFunctions"/> aggregate marker. A scalar subquery is a constant: its aggregates are its own.
	/// One instance per thread is reused: the walk runs on every count, and allocates nothing.</summary>
	private sealed class AggregateFinder : ExpressionVisitor
	{
		[ThreadStatic]
		private static AggregateFinder? t_cached;

		private bool _found;

		public static bool Contains(Expression expression)
		{
			AggregateFinder finder = t_cached ?? new AggregateFinder();
			t_cached = null;
			try
			{
				finder._found = false;
				_ = finder.Visit(expression);
				return finder._found;
			}
			finally
			{
				t_cached = finder;
			}
		}

		public override Expression? Visit(Expression? node) => _found ? node : base.Visit(node);

		protected override Expression VisitMethodCall(MethodCallExpression node)
		{
			if (node.Method.DeclaringType == typeof(SqlFunctions)
				&& node.Method.Name is "Count" or "CountDistinct" or "Sum" or "Avg" or "Min" or "Max")
			{
				_found = true;
				return node;
			}

			return base.VisitMethodCall(node);
		}
	}

	/// <summary>Writes a <see cref="SqlFunctions"/> aggregate marker as the SQL aggregate function.</summary>
	private void WriteSqlAggregate(SqlWriter w, MethodCallExpression methodCall, Bindings bindings)
	{
		string methodName = methodCall.Method.Name;

		if (methodName == "Count" && methodCall.Arguments.Count == 0)
		{
			w.Write("COUNT(*)");
			return;
		}

		if (methodCall.Arguments.Count != 1)
		{
			throw new NotSupportedException($"Sql.{methodName} requires exactly one column argument.");
		}

		string function = methodName switch
		{
			"Count" => "COUNT(",
			"CountDistinct" => "COUNT(DISTINCT ",
			"Sum" => "SUM(",
			"Avg" => "AVG(",
			"Min" => "MIN(",
			"Max" => "MAX(",
			_ => throw new NotSupportedException($"Sql aggregate function '{methodName}' is not supported.")
		};

		w.Write(function);
		WriteExpression(w, methodCall.Arguments[0], bindings);
		w.Write(')');
	}

	/// <summary>Extracts the <see cref="StringComparison"/> argument of a method call, if present.</summary>
	private static StringComparison? ExtractStringComparisonArgument(MethodCallExpression methodCall)
	{
		foreach (Expression argument in methodCall.Arguments)
		{
			if (argument.Type == typeof(StringComparison))
			{
				// Enum values in expression trees may be represented as Convert(Constant(int), EnumType): the Convert is
				// stripped and the raw int cast explicitly.
				Expression unwrapped = argument;
				while (unwrapped is UnaryExpression { NodeType: ExpressionType.Convert } conv)
				{
					unwrapped = conv.Operand;
				}

				if (unwrapped is ConstantExpression constant && constant.Value != null)
				{
					return (StringComparison)(int)Convert.ChangeType(constant.Value, typeof(int), CultureInfo.InvariantCulture);
				}

				// A comparison held in a variable or a field is evaluated; one computed from a column cannot be.
				if (TryEvaluateConstant(argument, out object? evaluated) && evaluated is StringComparison fromVariable)
				{
					return fromVariable;
				}

				throw new NotSupportedException(
					"The StringComparison of a string method must be a constant, a variable or a field, not a value read from a row.");
			}
		}

		return null;
	}

	/// <summary>Determines whether a <see cref="StringComparison"/> ignores case.</summary>
	private static bool IsCaseInsensitive(StringComparison? comparison) =>
		comparison is StringComparison.OrdinalIgnoreCase
			or StringComparison.CurrentCultureIgnoreCase
			or StringComparison.InvariantCultureIgnoreCase;
}
