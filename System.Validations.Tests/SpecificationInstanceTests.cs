namespace System.Validations.Tests;

using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;

public sealed class SpecificationInstanceTests
{
    [Fact]
    public void And_WithSpecification_CombinesCorrectly()
    {
        var left = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);
        var right = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age < 30);
		ISpecification<Person> combined = left.And(right);

        Assert.True(combined.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.False(combined.IsSatisfiedBy(new Person { Age = 5 }));
        Assert.False(combined.IsSatisfiedBy(new Person { Age = 40 }));
    }

    [Fact]
    public void And_WithExpression_CombinesCorrectly()
    {
        var left = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);
		ISpecification<Person> combined = left.And(p => p.Age < 30);

        Assert.True(combined.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.False(combined.IsSatisfiedBy(new Person { Age = 5 }));
    }

	[Fact]
	public void And_And_Or_Combine_A_Specification_And_An_Expression_Alike()
	{
		var left = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);
		ISpecification<Person> right = Specification.FromExpression<Person>(p => p.Age < 30);

		Assert.Equal(ExpressionType.And, left.And(right).Expression.Body.NodeType);
		Assert.Equal(ExpressionType.And, left.And(p => p.Age < 30).Expression.Body.NodeType);
		Assert.Equal(ExpressionType.Or, left.Or(right).Expression.Body.NodeType);
		Assert.Equal(ExpressionType.Or, left.Or(p => p.Age < 30).Expression.Body.NodeType);
	}

    [Fact]
    public void And_WithNullSpecification_ThrowsArgumentNullException()
    {
        var spec = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);

        Assert.Throws<ArgumentNullException>(() => spec.And((ISpecification<Person>)null!));
    }

    [Fact]
    public void And_WithNullExpression_ThrowsArgumentNullException()
    {
        var spec = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);

        Assert.Throws<ArgumentNullException>(() => spec.And((Expression<Func<Person, bool>>)null!));
    }

    [Fact]
    public void AndAlso_WithSpecification_CombinesCorrectly()
    {
        var left = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);
        var right = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age < 30);
		ISpecification<Person> combined = left.AndAlso(right);

        Assert.True(combined.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.False(combined.IsSatisfiedBy(new Person { Age = 5 }));
    }

    [Fact]
    public void AndAlso_WithExpression_CombinesCorrectly()
    {
        var left = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);
		ISpecification<Person> combined = left.AndAlso(p => p.Age < 30);

        Assert.True(combined.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.False(combined.IsSatisfiedBy(new Person { Age = 5 }));
    }

    [Fact]
    public void AndAlso_WithNullSpecification_ThrowsArgumentNullException()
    {
        var spec = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);

        Assert.Throws<ArgumentNullException>(() => spec.AndAlso((ISpecification<Person>)null!));
    }

    [Fact]
    public void AndAlso_WithNullExpression_ThrowsArgumentNullException()
    {
        var spec = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);

        Assert.Throws<ArgumentNullException>(() => spec.AndAlso((Expression<Func<Person, bool>>)null!));
    }

    [Fact]
    public void Or_WithSpecification_CombinesCorrectly()
    {
        var left = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);
        var right = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age < 5);
		ISpecification<Person> combined = left.Or(right);

        Assert.True(combined.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.True(combined.IsSatisfiedBy(new Person { Age = 3 }));
        Assert.False(combined.IsSatisfiedBy(new Person { Age = 7 }));
    }

    [Fact]
    public void Or_WithExpression_CombinesCorrectly()
    {
        var left = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);
		ISpecification<Person> combined = left.Or(p => p.Age < 5);

        Assert.True(combined.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.False(combined.IsSatisfiedBy(new Person { Age = 7 }));
    }

    [Fact]
    public void Or_WithNullSpecification_ThrowsArgumentNullException()
    {
        var spec = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);

        Assert.Throws<ArgumentNullException>(() => spec.Or((ISpecification<Person>)null!));
    }

    [Fact]
    public void Or_WithNullExpression_ThrowsArgumentNullException()
    {
        var spec = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);

        Assert.Throws<ArgumentNullException>(() => spec.Or((Expression<Func<Person, bool>>)null!));
    }

    [Fact]
    public void OrElse_WithSpecification_CombinesCorrectly()
    {
        var left = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);
        var right = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age < 5);
		ISpecification<Person> combined = left.OrElse(right);

        Assert.True(combined.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.False(combined.IsSatisfiedBy(new Person { Age = 7 }));
    }

    [Fact]
    public void OrElse_WithExpression_CombinesCorrectly()
    {
        var left = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);
		ISpecification<Person> combined = left.OrElse(p => p.Age < 5);

        Assert.True(combined.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.False(combined.IsSatisfiedBy(new Person { Age = 7 }));
    }

    [Fact]
    public void OrElse_WithNullSpecification_ThrowsArgumentNullException()
    {
        var spec = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);

        Assert.Throws<ArgumentNullException>(() => spec.OrElse((ISpecification<Person>)null!));
    }

    [Fact]
    public void OrElse_WithNullExpression_ThrowsArgumentNullException()
    {
        var spec = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);

        Assert.Throws<ArgumentNullException>(() => spec.OrElse((Expression<Func<Person, bool>>)null!));
    }

    [Fact]
    public void Not_InvertsSpecification()
    {
        var spec = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);
		ISpecification<Person> negated = spec.Not();

        Assert.False(negated.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.True(negated.IsSatisfiedBy(new Person { Age = 5 }));
    }

    [Fact]
    public void Operator_And_CombinesCorrectly()
    {
        var left = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);
        var right = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age < 30);
		ISpecification<Person> combined = left & right;

        Assert.True(combined.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.False(combined.IsSatisfiedBy(new Person { Age = 5 }));
    }

    [Fact]
    public void Operator_And_WithNullLeft_ThrowsArgumentNullException()
    {
        var right = (Specification<Person>)Specification.False<Person>();

        Assert.Throws<ArgumentNullException>(() =>
        {
            Specification<Person>? left = null;
            _ = left! & right;
        });
    }

    [Fact]
    public void Operator_Or_CombinesCorrectly()
    {
        var left = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);
        var right = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age < 5);
		ISpecification<Person> combined = left | right;

        Assert.True(combined.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.False(combined.IsSatisfiedBy(new Person { Age = 7 }));
    }

    [Fact]
    public void Operator_Or_WithNullLeft_ThrowsArgumentNullException()
    {
        var right = (Specification<Person>)Specification.False<Person>();

        Assert.Throws<ArgumentNullException>(() =>
        {
            Specification<Person>? left = null;
            _ = left! | right;
        });
    }

    [Fact]
    public void Operator_Not_Inverts()
    {
        var spec = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);
		ISpecification<Person> negated = !spec;

        Assert.False(negated.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.True(negated.IsSatisfiedBy(new Person { Age = 5 }));
    }

    [Fact]
    public void Operator_Not_WithNull_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
        {
            Specification<Person>? spec = null;
            _ = !spec!;
        });
    }

    [Fact]
    public void ImplicitConversion_FromExpression_CreatesSpecification()
    {
        Expression<Func<Person, bool>> expr = p => p.Age > 10;
        Specification<Person> spec = expr;

        Assert.True(spec.IsSatisfiedBy(new Person { Age = 20 }));
    }

    [Fact]
    public void ImplicitConversion_FromFunc_CreatesSpecification()
    {
        Func<Person, bool> func = p => p.Age > 10;
        Specification<Person> spec = func;

        Assert.True(spec.IsSatisfiedBy(new Person { Age = 20 }));
    }

    [Fact]
    public void ImplicitConversion_ToFunc_CreatesFunc()
    {
        var spec = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);
        var func = (Func<Person, bool>)spec;

        Assert.True(func(new Person { Age = 20 }));
    }

    [Fact]
    public void ExplicitConversion_ToExpression_CreatesExpression()
    {
        var spec = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);
        var expr = (Expression<Func<Person, bool>>)spec;

        Assert.True(expr.Compile()(new Person { Age = 20 }));
    }

    [Fact]
    public void DefaultConstructor_ReturnsSpecificationThatIsAlwaysTrue()
    {
        var spec = new Specification<Person>();

        Assert.True(spec.IsSatisfiedBy(new Person { Age = 0 }));
        Assert.True(spec.IsSatisfiedBy(new Person { Age = 100 }));
    }

    [Fact]
    public void GetHashCode_IsConsistentAcrossCalls()
    {
        var spec = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);
        var hash1 = spec.GetHashCode();
        var hash2 = spec.GetHashCode();

        Assert.Equal(hash1, hash2);
    }

    [Fact]
    public void IsSatisfiedBy_CompilesAndEvaluatesExpression()
    {
        var spec = (Specification<Person>)Specification.FromExpression<Person>(p => p.Name.Length > 3);

        Assert.True(spec.IsSatisfiedBy(new Person { Name = "Alice" }));
        Assert.False(spec.IsSatisfiedBy(new Person { Name = "Bob" }));
    }

    private sealed record Person
    {
        public string Name { get; init; } = string.Empty;
        public int Age { get; init; }
    }
}
