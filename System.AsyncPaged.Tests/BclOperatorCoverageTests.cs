
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Guards the invariant that makes the paged LINQ operators safe: every <b>deferred</b> operator of
/// <see cref="AsyncEnumerable"/> has a counterpart taking <see cref="IAsyncPagedEnumerable{T}"/>.
/// </summary>
/// <remarks>
/// The paged operators deliberately share the BCL names so they win overload resolution on the more
/// derived receiver. That only holds where a paged counterpart exists — anywhere one is missing, the
/// call compiles, runs, and silently returns a plain <see cref="IAsyncEnumerable{T}"/>, dropping the
/// pagination metadata with no diagnostic.
/// <para>
/// A new .NET release adding an operator would reopen that gap invisibly. This test fails instead.
/// </para>
/// <para>
/// Terminal operators are excluded on purpose: they return a scalar, so there is no pagination to
/// preserve and the BCL versions are the correct ones to use.
/// </para>
/// </remarks>
public sealed class BclOperatorCoverageTests
{
    [Fact]
    public void EveryDeferredBclOperator_HasAPagedCounterpart()
    {
        HashSet<string> paged = PagedOperatorNames();

        List<string> missing = [.. DeferredBclOperators()
            .Select(method => method.Name)
            .Distinct()
            .Where(name => !paged.Contains(name))
            .Order()];

        Assert.True(
            missing.Count == 0,
            $"These AsyncEnumerable operators have no paged counterpart, so calling them on a paged "
            + $"sequence silently degrades it to IAsyncEnumerable<T>: {string.Join(", ", missing)}.");
    }

    [Fact]
    public void DeferredOperatorDiscovery_FindsTheKnownSurface()
    {
        // Guards the reflection filter itself: if it silently matched nothing (or stopped matching
        // representative operators), the coverage test above would pass vacuously.
        List<string> discovered = [.. DeferredBclOperators().Select(method => method.Name).Distinct()];

        Assert.InRange(discovered.Count, 30, 100);
        Assert.Contains("Where", discovered);
        Assert.Contains("SelectMany", discovered);
        Assert.Contains("ThenByDescending", discovered);
        Assert.DoesNotContain("ToListAsync", discovered);
        Assert.DoesNotContain("CountAsync", discovered);
    }

    /// <summary>
    /// Public static <see cref="AsyncEnumerable"/> methods that both consume and produce a sequence.
    /// </summary>
    private static IEnumerable<MethodInfo> DeferredBclOperators() =>
        typeof(AsyncEnumerable)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => ConsumesSequence(method) && ProducesSequence(method));

    private static bool ConsumesSequence(MethodInfo method)
    {
        ParameterInfo[] parameters = method.GetParameters();

        return parameters.Length > 0 && IsSequence(parameters[0].ParameterType);
    }

    private static bool ProducesSequence(MethodInfo method) => IsSequence(method.ReturnType);

    private static bool IsSequence(Type type) =>
        type.IsGenericType
        && (type.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>)
            || type.GetGenericTypeDefinition() == typeof(IOrderedAsyncEnumerable<>));

    /// <summary>
    /// Names of every extension method in the library whose receiver is a paged sequence.
    /// </summary>
    private static HashSet<string> PagedOperatorNames()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);

        foreach (Type type in typeof(IAsyncPagedEnumerable<>).Assembly.GetExportedTypes()
            .Where(type => type is { IsAbstract: true, IsSealed: true }))
        {
            foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                ParameterInfo[] parameters = method.GetParameters();

                if (parameters.Length > 0 && IsPagedSequence(parameters[0].ParameterType))
                {
                    names.Add(method.Name);
                }
            }
        }

        return names;
    }

    private static bool IsPagedSequence(Type type) =>
        type.IsGenericType
        && (type.GetGenericTypeDefinition() == typeof(IAsyncPagedEnumerable<>)
            || type.GetGenericTypeDefinition() == typeof(IOrderedAsyncPagedEnumerable<>));
}
