using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;

namespace System.Validations.Tests;

/// <summary>A specification compiles its expression once; equality is the expression's; null operands are rejected.</summary>
public sealed class SpecificationCompilationTests
{
	[Fact]
	public void Specification_IsCompiledOnce()
	{
		Specification<int> positive = new(value => value > 0);

		// Explicit: an implicit conversion to Func made every IEnumerable extension call ambiguous (CS0121).
		var first = (Func<int, bool>)positive;
		var second = (Func<int, bool>)positive;

		Assert.Same(first, second);
		Assert.True(positive.IsSatisfiedBy(1));
		Assert.False(positive.IsSatisfiedBy(0));
	}

	[Fact]
	public void Specification_FromAFunc_KeepsTheDelegate()
	{
		Func<int, bool> even = value => value % 2 == 0;
		Specification<int> specification = even;

		Assert.Same(even, (Func<int, bool>)specification);
	}

	[Fact]
	public void EnumerableExtensions_UseTheCompiledPredicate()
	{
		Specification<int> positive = new(value => value > 0);
		int[] values = [-1, 2, 3];

		Assert.Equal([2, 3], values.Where(positive));
		Assert.Equal(2, values.Count(positive));
		Assert.True(values.Any(positive));
		Assert.Same((Func<int, bool>)positive, (Func<int, bool>)positive);
	}

	[Fact]
	public void Equality_IsTheExpressions()
	{
		Expression<Func<int, bool>> expression = value => value > 0;
		Specification<int> a = new(expression);
		Specification<int> b = new(expression);
		_ = a.IsSatisfiedBy(1); // compiles a only: the cache must not take part in equality

		Assert.Equal(a, b);
		Assert.Equal(a.GetHashCode(), b.GetHashCode());
		Assert.NotEqual(a, new Specification<int>(value => value > 0));
	}

	[Fact]
	public void CombiningSpecifications_WithANullOperand_ThrowsArgumentNullException()
	{
		Specification<string> some = new(value => value.Length > 0);

		Assert.Equal("left", Assert.Throws<ArgumentNullException>(() => new Specification<string>((ISpecification<string>)null!, some, ExpressionType.AndAlso)).ParamName);
		Assert.Equal("right", Assert.Throws<ArgumentNullException>(() => new Specification<string>(some, (ISpecification<string>)null!, ExpressionType.AndAlso)).ParamName);
		Assert.Equal("left", Assert.Throws<ArgumentNullException>(() => new Specification<string>((ISpecification<string>)null!, value => true, ExpressionType.AndAlso)).ParamName);
		Assert.Equal("right", Assert.Throws<ArgumentNullException>(() => new Specification<string>(value => true, (Expression<Func<string, bool>>)null!, ExpressionType.AndAlso)).ParamName);
	}
}
