namespace System.Validations.Tests;

using System.ComponentModel.DataAnnotations;
using System.Runtime.Serialization;

public sealed class MultipleValidationExceptionTests
{
    [Fact]
    public void Constructor_WithErrors_StoresErrors()
    {
        var results = new[]
        {
            new ValidationResult("Error 1", ["Prop1"]),
            new ValidationResult("Error 2", ["Prop2"]),
        };
        var ex = new MultipleValidationException(results);

        Assert.Equal(2, ex.Errors.Count());
        Assert.Contains(ex.Errors, r => r.ErrorMessage == "Error 1");
        Assert.Contains(ex.Errors, r => r.ErrorMessage == "Error 2");
    }

    [Fact]
    public void Constructor_WithErrors_NullErrors_ThrowsArgumentNull()
    {
        Assert.Throws<ArgumentNullException>(
            () => new MultipleValidationException(null!));
    }

    [Fact]
    public void Constructor_WithMessageAndErrors_StoresErrorsAndContainsMessage()
    {
        var results = new[]
        {
            new ValidationResult("E1", ["P1"]),
        };
        var ex = new MultipleValidationException("Custom message", results);

        Assert.Single(ex.Errors);
        Assert.Contains("Custom message", ex.Message);
    }

    [Fact]
    public void Constructor_WithMessageAndErrors_NullErrors_ThrowsArgumentNull()
    {
        Assert.Throws<ArgumentNullException>(
            () => new MultipleValidationException("msg", null!));
    }

    [Fact]
    public void Constructor_WithMessageErrorsAndInnerException_SetsInnerException()
    {
        var inner = new InvalidOperationException("inner");
        var results = new[] { new ValidationResult("E1", ["P1"]) };
        var ex = new MultipleValidationException("msg", results, inner);

        Assert.Same(inner, ex.InnerException);
    }

    [Fact]
    public void Constructor_WithMessageErrorsAndInnerException_NullErrors_ThrowsArgumentNull()
    {
        Assert.Throws<ArgumentNullException>(
            () => new MultipleValidationException("msg", null!, new Exception()));
    }

    [Fact]
    public void Constructor_WithSingleError_BuildsErrorMessage()
    {
        var results = new[] { new ValidationResult("Required", ["Name"]) };
        var ex = new MultipleValidationException(results);

        Assert.Contains("Required", ex.Message);
        Assert.Contains("Name", ex.Message);
    }

    [Fact]
    public void Constructor_WithMultipleErrors_BuildsAggregatedMessage()
    {
        var results = new[]
        {
            new ValidationResult("Required", ["Name"]),
            new ValidationResult("Out of range", ["Age"]),
        };
        var ex = new MultipleValidationException(results);

        Assert.Contains("Required", ex.Message);
        Assert.Contains("Out of range", ex.Message);
    }

    [Fact]
    public void Errors_ReturnsSameEnumerable_AsProvided()
    {
        var list = new List<ValidationResult> { new("E1", ["P1"]) };
        var ex = new MultipleValidationException(list);

        Assert.Same(list, ex.Errors);
    }

    [Fact]
    public void IsSerializable()
    {
        var results = new[] { new ValidationResult("Err", ["Prop"]) };
        var ex = new MultipleValidationException("test", results);

        var info = new SerializationInfo(typeof(MultipleValidationException), new FormatterConverter());
        var context = new StreamingContext();
        ex.GetObjectData(info, context);

        Assert.Equal(ex.Message, info.GetString("Message"));
        var deserializedErrors =
            info.GetValue("errors", typeof(IEnumerable<ValidationResult>)) as IEnumerable<ValidationResult>;
        Assert.NotNull(deserializedErrors);
        Assert.Single(deserializedErrors);
    }

    [Fact]
    public void SerializationConstructor_RestoresErrors()
    {
        var results = new[] { new ValidationResult("Err", ["Prop"]) };
        var original = new MultipleValidationException("test", results);

        var info = new SerializationInfo(typeof(MultipleValidationException), new FormatterConverter());
        var context = new StreamingContext();
        original.GetObjectData(info, context);

        var restored = new MultipleValidationException(info, context);

        Assert.Single(restored.Errors);
        Assert.Equal("Err", restored.Errors.First().ErrorMessage);
    }

    [Fact]
    public void SerializationConstructor_WhenErrorsNotInInfo_ThrowsSerializationException()
    {
        var info = new SerializationInfo(typeof(MultipleValidationException), new FormatterConverter());
        info.AddValue("ClassName", "x", typeof(string));
        info.AddValue("Message", "x", typeof(string));
        info.AddValue("InnerException", null, typeof(Exception));
        info.AddValue("HelpURL", null, typeof(string));
        info.AddValue("StackTraceString", null, typeof(string));
        info.AddValue("RemoteStackTraceString", null, typeof(string));
        info.AddValue("RemoteStackIndex", 0, typeof(int));
        info.AddValue("ExceptionMethod", null, typeof(string));
        info.AddValue("HResult", 0, typeof(int));
        info.AddValue("Source", null, typeof(string));

        var context = new StreamingContext();
        Assert.Throws<SerializationException>(() => new MultipleValidationException(info, context));
    }

    [Fact]
    public void InheritsFromValidationException()
    {
        var ex = new MultipleValidationException([new ValidationResult("E", ["P"])]);
        Assert.IsAssignableFrom<ValidationException>(ex);
    }
}

public sealed class ValidationExtensionsTests
{
    [Fact]
    public void ToValidationException_SingleResult_ReturnsValidationException()
    {
        var results = new[] { new ValidationResult("Single error", ["Prop"]) };
        ValidationException ex = results.ToValidationException();

        Assert.IsType<ValidationException>(ex);
        Assert.IsNotType<MultipleValidationException>(ex);
    }

    [Fact]
    public void ToValidationException_SingleResult_HasCorrectErrorMessage()
    {
        var results = new[] { new ValidationResult("Required", ["Name"]) };
        ValidationException ex = results.ToValidationException();

        Assert.Equal("Required", ex.ValidationResult.ErrorMessage);
        Assert.Contains("Name", ex.ValidationResult.MemberNames);
    }

    [Fact]
    public void ToValidationException_MultipleResults_ReturnsMultipleValidationException()
    {
        var results = new[]
        {
            new ValidationResult("Error 1", ["Prop1"]),
            new ValidationResult("Error 2", ["Prop2"]),
        };
        ValidationException ex = results.ToValidationException();

        var multiEx = Assert.IsType<MultipleValidationException>(ex);
        Assert.Equal(2, multiEx.Errors.Count());
    }

    [Fact]
    public void ToValidationException_MultipleResults_ContainsAllErrors()
    {
        var results = new[]
        {
            new ValidationResult("Error 1", ["Prop1"]),
            new ValidationResult("Error 2", ["Prop2"]),
        };
        var ex = (MultipleValidationException)results.ToValidationException();

        Assert.Contains(ex.Errors, r => r.ErrorMessage == "Error 1");
        Assert.Contains(ex.Errors, r => r.ErrorMessage == "Error 2");
    }

    [Fact]
    public void ToValidationException_EmptyCollection_ThrowsInvalidOperation()
    {
        var results = Array.Empty<ValidationResult>();

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => results.ToValidationException());
        Assert.Contains("empty", ex.Message);
    }

    [Fact]
    public void ToValidationException_NullCollection_ThrowsArgumentNull()
    {
        IEnumerable<ValidationResult>? results = null;

        ArgumentNullException ex = Assert.Throws<ArgumentNullException>(
            () => results!.ToValidationException());
        Assert.Equal("validationResults", ex.ParamName);
    }

    [Fact]
    public void ToValidationException_SingleResultWithNoMemberNames_ReturnsValidationException()
    {
        var results = new[] { new ValidationResult("Global error") };
        ValidationException ex = results.ToValidationException();

        Assert.IsType<ValidationException>(ex);
    }

    [Fact]
    public void ToValidationException_MultipleResultsWithNoMemberNames_ReturnsMultipleValidationException()
    {
        var results = new[]
        {
            new ValidationResult("Global error 1"),
            new ValidationResult("Global error 2"),
        };
        var ex = (MultipleValidationException)results.ToValidationException();

        Assert.Equal(2, ex.Errors.Count());
    }

    [Fact]
    public void ToValidationException_ResultOrderIsPreserved()
    {
        var results = new[]
        {
            new ValidationResult("First", ["A"]),
            new ValidationResult("Second", ["B"]),
            new ValidationResult("Third", ["C"]),
        };
        var ex = (MultipleValidationException)results.ToValidationException();

        Assert.Equal("First", ex.Errors.ElementAt(0).ErrorMessage);
        Assert.Equal("Second", ex.Errors.ElementAt(1).ErrorMessage);
        Assert.Equal("Third", ex.Errors.ElementAt(2).ErrorMessage);
    }
}
