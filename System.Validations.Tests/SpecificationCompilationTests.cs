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

	[Fact] // final review: the README's specification sample did not compile (CS0019, CS0030); this is that sample
	public void ReadmeSample_Compiles()
	{
		User[] users = [new("Ada", 36), new(null, 12)];
		User user = users[0];

		Specification<User> named = new(u => u.Name != null);
		Specification<User> adult = new(u => u.Age > 17);

		ISpecification<User> both = Specification.All(named, adult);
		ISpecification<User> either = Specification.Any(named, adult);
		ISpecification<User> notAdult = Specification.Not(adult);
		ISpecification<User> combined = named & adult;
		ISpecification<User> grown = Specification.GreaterThan<User, int>(u => u.Age, 17).And(Specification.IsNotNull<User, string>(u => u.Name));

		bool ok = adult.IsSatisfiedBy(user);
		IEnumerable<User> adults = users.Where(adult);
		int count = users.Count(adult);
		var predicate = (Func<User, bool>)adult;
		IQueryable<User> query = users.AsQueryable().Where(adult);

		Assert.True(ok && both.IsSatisfiedBy(user) && either.IsSatisfiedBy(user) && !notAdult.IsSatisfiedBy(user));
		Assert.True(combined.IsSatisfiedBy(user) && grown.IsSatisfiedBy(user) && predicate(user));
		Assert.Single(adults);
		Assert.Equal(1, count);
		Assert.Single(query);
	}

	public sealed record User(string? Name, int Age);
}
