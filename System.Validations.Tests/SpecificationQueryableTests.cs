namespace System.Validations.Tests;

using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;

public sealed class SpecificationQueryableTests
{
	private static readonly Item[] Items = [new(1), new(5), new(9)];

	[Fact] // AndAlso is an extension of ISpecification<T>, like OrElse
	public void AndAlso_OnTheInterface_CombinesWithShortCircuit()
	{
		ISpecification<Item> spec = Specification.GreaterThan<Item, int>(i => i.Value, 2)
			.AndAlso(Specification.LessThan<Item, int>(i => i.Value, 8));

		Assert.Equal([5], Items.Where(spec).Select(i => i.Value));
	}

	[Fact] // on a query, the operators translate the specification: nothing is enumerated client-side
	public void QueryableOperators_RunOnTheProvider()
	{
		ISpecification<Item> big = Specification.GreaterThan<Item, int>(i => i.Value, 4);
		var query = new ProviderOnly<Item>(Items.AsQueryable());

		Assert.True(query.Any(big));
		Assert.False(query.All(big));
		Assert.Equal(5, query.First(big).Value);
		Assert.Equal(5, query.FirstOrDefault(big)!.Value);
		Assert.Equal(1, query.Single(Specification.LessThan<Item, int>(i => i.Value, 2)).Value);
		Assert.Null(query.SingleOrDefault(Specification.LessThan<Item, int>(i => i.Value, 0)));
		Assert.Equal(2, query.Count(big));

		Assert.Equal(
			["Any", "All", "First", "FirstOrDefault", "Single", "SingleOrDefault", "Count"],
			query.Executed.Select(e => ((MethodCallExpression)e).Method.Name));
	}

	private sealed record Item(int Value);

	// A query whose provider executes operators, but whose enumeration fails: an operator that enumerates the source
	// client-side throws.
	private sealed class ProviderOnly<T>(IQueryable<T> inner) : IQueryable<T>, IQueryProvider
	{
		public List<Expression> Executed { get; } = [];

		public Type ElementType => inner.ElementType;

		public Expression Expression => inner.Expression;

		public IQueryProvider Provider => this;

		public IEnumerator<T> GetEnumerator() => throw new InvalidOperationException("Enumerated client-side.");

		IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

		public IQueryable CreateQuery(Expression expression) => throw new NotSupportedException();

		public IQueryable<TElement> CreateQuery<TElement>(Expression expression) => throw new NotSupportedException();

		public object? Execute(Expression expression) => throw new NotSupportedException();

		public TResult Execute<TResult>(Expression expression)
		{
			Executed.Add(expression);
			return inner.Provider.Execute<TResult>(expression);
		}
	}
}
