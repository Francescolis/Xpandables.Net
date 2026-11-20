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
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Guards the invariant that makes the paged LINQ operators safe: every <b>deferred</b> overload of
/// <see cref="AsyncEnumerable"/> has a paged counterpart with the same CLR shape.
/// </summary>
/// <remarks>
/// The paged overloads win overload resolution only where one exists for the exact shape used:
/// anywhere one is missing, the call silently binds the BCL and returns a plain
/// <see cref="IAsyncEnumerable{T}"/>, dropping the pagination. The key is the one of the paged-operator
/// generator (spec 4.3): name, method arity, receiver kind and type argument, then the ref kind and type
/// of every later parameter, method type parameters written <c>!!ordinal</c>; parameter names,
/// defaults and nullable annotations are ignored. A failure names each missing overload: the paged-operator
/// generator could not write it (see its XPG001 diagnostic in the build) — declare it by hand.
/// </remarks>
public sealed class BclOperatorCoverageTests
{
	[Fact]
	public void EveryDeferredBclOverload_HasAPagedCounterpart()
	{
		HashSet<string> paged = [.. PagedOverloads().Select(Key)];

		List<string> missing = [.. DeferredBclOverloads()
			.Select(Key)
			.Where(key => !paged.Contains(key))
			.Order(StringComparer.Ordinal)];

		Assert.True(
			missing.Count == 0,
			"These AsyncEnumerable overloads have no paged counterpart, so calling them on a paged "
			+ "sequence silently degrades it to IAsyncEnumerable<T>:" + Environment.NewLine
			+ string.Join(Environment.NewLine, missing));
	}

	[Fact]
	public void DeferredOverloadDiscovery_FindsTheKnownSurface()
	{
		// Guards the reflection filter itself: 105 overloads over 42 names in the .NET 11 ref pack (11.0.0). .NET 10 had
		// 93 over 41: .NET 11 adds FullJoin and tuple-returning Join, GroupJoin, LeftJoin and RightJoin. A new BCL operator
		// changes these numbers on purpose: update them together with the regenerated paged overloads.
		List<MethodInfo> discovered = [.. DeferredBclOverloads()];

		Assert.Equal(105, discovered.Count);
		Assert.Equal(42, discovered.Select(method => method.Name).Distinct().Count());
		Assert.Equal(105, discovered.Select(Key).Distinct().Count());
	}

	private static IEnumerable<MethodInfo> DeferredBclOverloads() =>
		typeof(AsyncEnumerable)
			.GetMethods(BindingFlags.Public | BindingFlags.Static)
			.Where(method => method.GetParameters() is [var receiver, ..]
				&& ReceiverKind(receiver.ParameterType, typeof(IAsyncEnumerable<>), typeof(IOrderedAsyncEnumerable<>)) is not null
				&& ReceiverKind(method.ReturnType, typeof(IAsyncEnumerable<>), typeof(IOrderedAsyncEnumerable<>)) is not null);

	private static IEnumerable<MethodInfo> PagedOverloads() =>
		typeof(IAsyncPagedEnumerable<>).Assembly.GetExportedTypes()
			.Where(type => type is { IsAbstract: true, IsSealed: true })
			.SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
			.Where(method => method.GetParameters() is [var receiver, ..]
				&& ReceiverKind(receiver.ParameterType, typeof(IAsyncPagedEnumerable<>), typeof(IOrderedAsyncPagedEnumerable<>)) is not null);

	private static string? ReceiverKind(Type type, Type plain, Type ordered)
	{
		if (!type.IsGenericType)
		{
			return null;
		}

		Type definition = type.GetGenericTypeDefinition();
		return definition == plain ? "S" : definition == ordered ? "O" : null;
	}

	/// <summary>Same key for a BCL overload and a paged overload of the same CLR shape.</summary>
	private static string Key(MethodInfo method)
	{
		ParameterInfo[] parameters = method.GetParameters();
		Type receiver = parameters[0].ParameterType;
		string kind = ReceiverKind(receiver, typeof(IAsyncEnumerable<>), typeof(IOrderedAsyncEnumerable<>))
			?? ReceiverKind(receiver, typeof(IAsyncPagedEnumerable<>), typeof(IOrderedAsyncPagedEnumerable<>))!;

		IEnumerable<string> rest = parameters.Skip(1).Select(parameter =>
			(parameter.ParameterType.IsByRef ? parameter.IsOut ? "out " : parameter.IsIn ? "in " : "ref " : string.Empty)
			+ Render(parameter.ParameterType.IsByRef ? parameter.ParameterType.GetElementType()! : parameter.ParameterType));

		return $"{method.Name}`{method.GetGenericArguments().Length}({kind}<{Render(receiver.GetGenericArguments()[0])}>"
			+ string.Concat(rest.Select(part => ", " + part)) + ")";
	}

	private static string Render(Type type)
	{
		if (type.IsGenericMethodParameter)
		{
			return "!!" + type.GenericParameterPosition;
		}

		if (type.IsArray)
		{
			return Render(type.GetElementType()!) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
		}

		if (type.IsGenericType)
		{
			string definition = type.GetGenericTypeDefinition().FullName!;
			return definition[..definition.IndexOf('`', StringComparison.Ordinal)]
				+ "<" + string.Join(", ", type.GetGenericArguments().Select(Render)) + ">";
		}

		return type.FullName!;
	}
}
