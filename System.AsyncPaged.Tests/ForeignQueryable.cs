using System.Collections;
using System.Linq.Expressions;

namespace System.AsyncPaged.Tests;

/// <summary>
/// A query whose provider is not <see cref="EnumerableQuery"/>: it runs on LINQ to Objects, but the library sees a
/// database-like provider (its keyset filter is an expression, its count is not synchronous). The provider counts the
/// scalar queries it executes (a count, a <c>First</c>) and the queries it enumerates, and records the last expression it created or executed.
/// </summary>
internal sealed class ForeignQueryable<T> : IOrderedQueryable<T>
{
	private readonly IQueryable<T> _inner;

	internal ForeignQueryable(IQueryable<T> inner)
		: this(inner, new ForeignQueryProvider(inner.Provider))
	{
	}

	internal ForeignQueryable(IQueryable<T> inner, ForeignQueryProvider provider)
	{
		_inner = inner;
		ForeignProvider = provider;
	}

	public ForeignQueryProvider ForeignProvider { get; }

	public Type ElementType => typeof(T);

	public Expression Expression => _inner.Expression;

	public IQueryProvider Provider => ForeignProvider;

	public IEnumerator<T> GetEnumerator()
	{
		ForeignProvider.Enumerations++;
		return _inner.GetEnumerator();
	}

	IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

internal sealed class ForeignQueryProvider(IQueryProvider inner) : IQueryProvider
{
	public int Executions { get; private set; }

	/// <summary>The queries enumerated (a page read).</summary>
	public int Enumerations { get; set; }

	public IQueryable CreateQuery(Expression expression) => throw new NotSupportedException();

	public Expression? LastExpression { get; private set; }

	public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
	{
		LastExpression = expression;
		return new ForeignQueryable<TElement>(inner.CreateQuery<TElement>(expression), this);
	}

	public object? Execute(Expression expression) => throw new NotSupportedException();

	public TResult Execute<TResult>(Expression expression)
	{
		Executions++;
		LastExpression = expression;
		return inner.Execute<TResult>(expression);
	}
}
