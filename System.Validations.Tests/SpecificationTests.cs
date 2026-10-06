namespace System.Validations.Tests;

using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;

public sealed class SpecificationTests
{
    [Fact]
    public void FromExpression_WithExpression_ReturnsSpecificationThatEvaluatesCorrectly()
    {
		ISpecification<Person> spec = Specification.FromExpression<Person>(p => p.Age > 18);

        Assert.True(spec.IsSatisfiedBy(new Person { Age = 25 }));
        Assert.False(spec.IsSatisfiedBy(new Person { Age = 15 }));
    }

    [Fact]
    public void FromExpression_WithNullExpression_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Specification.FromExpression<Person>(null!));
    }

    [Fact]
    public void True_ReturnsSpecificationThatIsAlwaysSatisfied()
    {
		ISpecification<Person> spec = Specification.True<Person>();

        Assert.True(spec.IsSatisfiedBy(new Person { Age = 0 }));
        Assert.True(spec.IsSatisfiedBy(new Person { Age = 100 }));
    }

    [Fact]
    public void False_ReturnsSpecificationThatIsNeverSatisfied()
    {
		ISpecification<Person> spec = Specification.False<Person>();

        Assert.False(spec.IsSatisfiedBy(new Person { Age = 0 }));
        Assert.False(spec.IsSatisfiedBy(new Person { Age = 100 }));
    }

    [Fact]
    public void And_WithBothTrue_ReturnsTrue()
    {
		ISpecification<Person> left = Specification.FromExpression<Person>(p => p.Age > 10);
		ISpecification<Person> right = Specification.FromExpression<Person>(p => p.Age < 30);
		ISpecification<Person> combined = Specification.And(left, right);

        Assert.True(combined.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.False(combined.IsSatisfiedBy(new Person { Age = 5 }));
        Assert.False(combined.IsSatisfiedBy(new Person { Age = 40 }));
    }

    [Fact]
    public void And_WithNullLeft_ThrowsArgumentNullException()
    {
		ISpecification<Person> right = Specification.True<Person>();

        Assert.Throws<ArgumentNullException>(() => Specification.And<Person>(null!, right));
    }

    [Fact]
    public void And_WithNullRight_ThrowsArgumentNullException()
    {
		ISpecification<Person> left = Specification.True<Person>();

        Assert.Throws<ArgumentNullException>(() => Specification.And(left, null!));
    }

    [Fact]
    public void AndAlso_WithBothTrue_ReturnsTrue()
    {
		ISpecification<Person> left = Specification.FromExpression<Person>(p => p.Age > 10);
		ISpecification<Person> right = Specification.FromExpression<Person>(p => p.Age < 30);
		ISpecification<Person> combined = Specification.AndAlso(left, right);

        Assert.True(combined.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.False(combined.IsSatisfiedBy(new Person { Age = 5 }));
    }

    [Fact]
    public void AndAlso_WithNullLeft_ThrowsArgumentNullException()
    {
		ISpecification<Person> right = Specification.True<Person>();

        Assert.Throws<ArgumentNullException>(() => Specification.AndAlso<Person>(null!, right));
    }

    [Fact]
    public void AndAlso_WithNullRight_ThrowsArgumentNullException()
    {
		ISpecification<Person> left = Specification.True<Person>();

        Assert.Throws<ArgumentNullException>(() => Specification.AndAlso(left, null!));
    }

    [Fact]
    public void Or_WithOneTrue_ReturnsTrue()
    {
		ISpecification<Person> left = Specification.FromExpression<Person>(p => p.Age > 10);
		ISpecification<Person> right = Specification.FromExpression<Person>(p => p.Age < 5);
		ISpecification<Person> combined = Specification.Or(left, right);

        Assert.True(combined.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.True(combined.IsSatisfiedBy(new Person { Age = 3 }));
        Assert.False(combined.IsSatisfiedBy(new Person { Age = 7 }));
    }

    [Fact]
    public void Or_WithNullLeft_ThrowsArgumentNullException()
    {
		ISpecification<Person> right = Specification.True<Person>();

        Assert.Throws<ArgumentNullException>(() => Specification.Or<Person>(null!, right));
    }

    [Fact]
    public void Or_WithNullRight_ThrowsArgumentNullException()
    {
		ISpecification<Person> left = Specification.True<Person>();

        Assert.Throws<ArgumentNullException>(() => Specification.Or(left, null!));
    }

    [Fact]
    public void OrElse_WithOneTrue_ReturnsTrue()
    {
		ISpecification<Person> left = Specification.FromExpression<Person>(p => p.Age > 10);
		ISpecification<Person> right = Specification.FromExpression<Person>(p => p.Age < 5);
		ISpecification<Person> combined = Specification.OrElse(left, right);

        Assert.True(combined.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.True(combined.IsSatisfiedBy(new Person { Age = 3 }));
        Assert.False(combined.IsSatisfiedBy(new Person { Age = 7 }));
    }

    [Fact]
    public void OrElse_WithNullLeft_ThrowsArgumentNullException()
    {
		ISpecification<Person> right = Specification.True<Person>();

        Assert.Throws<ArgumentNullException>(() => Specification.OrElse<Person>(null!, right));
    }

    [Fact]
    public void OrElse_WithNullRight_ThrowsArgumentNullException()
    {
		ISpecification<Person> left = Specification.True<Person>();

        Assert.Throws<ArgumentNullException>(() => Specification.OrElse(left, null!));
    }

    [Fact]
    public void Not_InvertsSpecification()
    {
		ISpecification<Person> spec = Specification.FromExpression<Person>(p => p.Age > 10);
		ISpecification<Person> negated = Specification.Not(spec);

        Assert.False(negated.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.True(negated.IsSatisfiedBy(new Person { Age = 5 }));
    }

    [Fact]
    public void Not_WithNullSpecification_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Specification.Not<Person>(null!));
    }

    [Fact]
    public void All_WithAllMatching_ReturnsTrue()
    {
        var specs = new ISpecification<Person>[]
        {
            Specification.FromExpression<Person>(p => p.Age > 10),
            Specification.FromExpression<Person>(p => p.Age < 30),
        };
		ISpecification<Person> all = Specification.All(specs);

        Assert.True(all.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.False(all.IsSatisfiedBy(new Person { Age = 5 }));
        Assert.False(all.IsSatisfiedBy(new Person { Age = 40 }));
    }

    [Fact]
    public void All_WithEmptySpecifications_ReturnsTrue()
    {
		ISpecification<Person> all = Specification.All<Person>();

        Assert.True(all.IsSatisfiedBy(new Person { Age = 0 }));
    }

    [Fact]
    public void All_WithNullSpecifications_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Specification.All<Person>(null!));
    }

    [Fact]
    public void Any_WithAnyMatching_ReturnsTrue()
    {
        var specs = new ISpecification<Person>[]
        {
            Specification.FromExpression<Person>(p => p.Age > 10),
            Specification.FromExpression<Person>(p => p.Age < 5),
        };
		ISpecification<Person> any = Specification.Any(specs);

        Assert.True(any.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.True(any.IsSatisfiedBy(new Person { Age = 3 }));
        Assert.False(any.IsSatisfiedBy(new Person { Age = 7 }));
    }

    [Fact]
    public void Any_WithEmptySpecifications_ReturnsFalse()
    {
		ISpecification<Person> any = Specification.Any<Person>();

        Assert.False(any.IsSatisfiedBy(new Person { Age = 0 }));
    }

    [Fact]
    public void Any_WithNullSpecifications_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Specification.Any<Person>(null!));
    }

    [Fact]
    public void Equal_WithMatchingValue_ReturnsTrue()
    {
		ISpecification<Person> spec = Specification.Equal<Person, string>(p => p.Name, "Alice");

        Assert.True(spec.IsSatisfiedBy(new Person { Name = "Alice" }));
        Assert.False(spec.IsSatisfiedBy(new Person { Name = "Bob" }));
    }

    [Fact]
    public void Equal_WithNullSelector_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Specification.Equal<Person, string>(null!, "value"));
    }

    [Fact]
    public void NotEqual_WithNonMatchingValue_ReturnsTrue()
    {
		ISpecification<Person> spec = Specification.NotEqual<Person, string>(p => p.Name, "Alice");

        Assert.True(spec.IsSatisfiedBy(new Person { Name = "Bob" }));
        Assert.False(spec.IsSatisfiedBy(new Person { Name = "Alice" }));
    }

    [Fact]
    public void NotEqual_WithNullSelector_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Specification.NotEqual<Person, string>(null!, "value"));
    }

    [Fact]
    public void IsNull_WithNullValue_ReturnsTrue()
    {
		ISpecification<Person> spec = Specification.IsNull<Person, string>(p => p.MiddleName);

        Assert.True(spec.IsSatisfiedBy(new Person { MiddleName = null }));
        Assert.False(spec.IsSatisfiedBy(new Person { MiddleName = "M" }));
    }

    [Fact]
    public void IsNull_WithNullSelector_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Specification.IsNull<Person, string>(null!));
    }

    [Fact]
    public void IsNotNull_WithNonNullValue_ReturnsTrue()
    {
		ISpecification<Person> spec = Specification.IsNotNull<Person, string>(p => p.MiddleName);

        Assert.True(spec.IsSatisfiedBy(new Person { MiddleName = "M" }));
        Assert.False(spec.IsSatisfiedBy(new Person { MiddleName = null }));
    }

    [Fact]
    public void IsNotNull_WithNullSelector_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Specification.IsNotNull<Person, string>(null!));
    }

    [Fact]
    public void Contains_WithMatchingSubstring_ReturnsTrue()
    {
		ISpecification<Person> spec = Specification.Contains<Person>(p => p.Name, "li");

        Assert.True(spec.IsSatisfiedBy(new Person { Name = "Alice" }));
        Assert.False(spec.IsSatisfiedBy(new Person { Name = "Bob" }));
    }

    [Fact]
    public void Contains_WithNullSelector_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Specification.Contains<Person>(null!, "value"));
    }

    [Fact]
    public void Contains_WithNullValue_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Specification.Contains<Person>(p => p.Name, null!));
    }

    [Fact]
    public void StartsWith_WithMatchingPrefix_ReturnsTrue()
    {
		ISpecification<Person> spec = Specification.StartsWith<Person>(p => p.Name, "Ali");

        Assert.True(spec.IsSatisfiedBy(new Person { Name = "Alice" }));
        Assert.False(spec.IsSatisfiedBy(new Person { Name = "Bob" }));
    }

    [Fact]
    public void StartsWith_WithNullSelector_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Specification.StartsWith<Person>(null!, "value"));
    }

    [Fact]
    public void StartsWith_WithNullValue_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Specification.StartsWith<Person>(p => p.Name, null!));
    }

    [Fact]
    public void EndsWith_WithMatchingSuffix_ReturnsTrue()
    {
		ISpecification<Person> spec = Specification.EndsWith<Person>(p => p.Name, "ice");

        Assert.True(spec.IsSatisfiedBy(new Person { Name = "Alice" }));
        Assert.False(spec.IsSatisfiedBy(new Person { Name = "Bob" }));
    }

    [Fact]
    public void EndsWith_WithNullSelector_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Specification.EndsWith<Person>(null!, "value"));
    }

    [Fact]
    public void EndsWith_WithNullValue_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Specification.EndsWith<Person>(p => p.Name, null!));
    }

    [Fact]
    public void GreaterThan_WithMatchingValue_ReturnsTrue()
    {
		ISpecification<Person> spec = Specification.GreaterThan<Person, int>(p => p.Age, 18);

        Assert.True(spec.IsSatisfiedBy(new Person { Age = 25 }));
        Assert.False(spec.IsSatisfiedBy(new Person { Age = 15 }));
    }

    [Fact]
    public void GreaterThan_WithNullSelector_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Specification.GreaterThan<Person, int>(null!, 10));
    }

    [Fact]
    public void LessThan_WithMatchingValue_ReturnsTrue()
    {
		ISpecification<Person> spec = Specification.LessThan<Person, int>(p => p.Age, 18);

        Assert.True(spec.IsSatisfiedBy(new Person { Age = 15 }));
        Assert.False(spec.IsSatisfiedBy(new Person { Age = 25 }));
    }

    [Fact]
    public void LessThan_WithNullSelector_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Specification.LessThan<Person, int>(null!, 10));
    }

    [Fact]
    public void IsSatisfiedBy_WithNullSource_ThrowsArgumentNullException()
    {
		ISpecification<Person> spec = Specification.True<Person>();

        Assert.Throws<ArgumentNullException>(() => spec.IsSatisfiedBy(null!));
    }

    [Fact]
    public void ToExpression_WithSpecification_ReturnsExpression()
    {
        var spec = (Specification<Person>)Specification.FromExpression<Person>(p => p.Age > 10);
        var expr = Specification.ToExpression(spec);

        Assert.NotNull(expr);
    }

    [Fact]
    public void ToExpression_WithNull_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Specification.ToExpression<Person>(null!));
    }

    [Fact]
    public void All_WithSingleSpec_ReturnsThatSpec()
    {
		ISpecification<Person> spec = Specification.FromExpression<Person>(p => p.Age > 10);
		ISpecification<Person> all = Specification.All(spec);

        Assert.True(all.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.False(all.IsSatisfiedBy(new Person { Age = 5 }));
    }

    [Fact]
    public void Any_WithSingleSpec_ReturnsThatSpec()
    {
		ISpecification<Person> spec = Specification.FromExpression<Person>(p => p.Age > 10);
		ISpecification<Person> any = Specification.Any(spec);

        Assert.True(any.IsSatisfiedBy(new Person { Age = 20 }));
        Assert.False(any.IsSatisfiedBy(new Person { Age = 5 }));
    }

	[Fact]
	public void All_ShortCircuits_LaterSpecificationsNotEvaluatedOnFailure()
	{
		ISpecification<Person> hasMiddleName = Specification.IsNotNull<Person, string>(p => p.MiddleName);
		ISpecification<Person> longMiddleName = Specification.FromExpression<Person>(p => p.MiddleName!.Length > 3);

		ISpecification<Person> spec = Specification.All(hasMiddleName, longMiddleName);

		Assert.False(spec.IsSatisfiedBy(new Person { MiddleName = null }));
		Assert.True(spec.IsSatisfiedBy(new Person { MiddleName = "Alexander" }));
	}

	[Fact]
	public void Any_ShortCircuits_LaterSpecificationsNotEvaluatedOnSuccess()
	{
		ISpecification<Person> noMiddleName = Specification.IsNull<Person, string>(p => p.MiddleName);
		ISpecification<Person> longMiddleName = Specification.FromExpression<Person>(p => p.MiddleName!.Length > 3);

		ISpecification<Person> spec = Specification.Any(noMiddleName, longMiddleName);

		Assert.True(spec.IsSatisfiedBy(new Person { MiddleName = null }));
		Assert.False(spec.IsSatisfiedBy(new Person { MiddleName = "Al" }));
	}

	[Fact]
	public void GreaterThan_And_LessThan_Compare_Strings_Without_An_Operator()
	{
		ISpecification<Person> after = Specification.GreaterThan<Person, string>(p => p.Name, "m");
		ISpecification<Person> before = Specification.LessThan<Person, string>(p => p.Name, "m");

		Assert.True(after.IsSatisfiedBy(new Person { Name = "z" }));
		Assert.False(after.IsSatisfiedBy(new Person { Name = "a" }));
		Assert.True(before.IsSatisfiedBy(new Person { Name = "a" }));
		Assert.False(before.IsSatisfiedBy(new Person { Name = "z" }));
	}

	[Fact]
	public void GreaterThan_And_LessThan_Compare_Guids()
	{
		Guid low = Guid.Parse("00000000-0000-0000-0000-000000000001");
		Guid high = Guid.Parse("00000000-0000-0000-0000-000000000002");

		Assert.True(Specification.GreaterThan<Guid, Guid>(g => g, low).IsSatisfiedBy(high));
		Assert.False(Specification.GreaterThan<Guid, Guid>(g => g, high).IsSatisfiedBy(low));
		Assert.True(Specification.LessThan<Guid, Guid>(g => g, high).IsSatisfiedBy(low));
	}

	[Fact]
	public void GreaterThan_And_LessThan_Use_The_Operator_When_The_Type_Has_One()
	{
		var low = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

		Assert.Equal(ExpressionType.GreaterThan, Specification.GreaterThan<DateTimeOffset, DateTimeOffset>(d => d, low).Expression.Body.NodeType);
		Assert.Equal(ExpressionType.LessThan, Specification.LessThan<Person, int>(p => p.Age, 3).Expression.Body.NodeType);
	}

    private sealed record Person
    {
        public string Name { get; init; } = string.Empty;
        public int Age { get; init; }
        public string? MiddleName { get; init; }
    }
}
