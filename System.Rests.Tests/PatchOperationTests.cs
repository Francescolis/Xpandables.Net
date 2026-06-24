using System.Collections.ObjectModel;
using System.Text.Json;
using System.Rests;

namespace System.Rests.Tests;

public sealed class PatchOperationTests
{
    [Fact]
    public void Constructor_WithOpAndPath_SetsProperties()
    {
        var op = new PatchOperation("add", "/a/b/c");
        Assert.Equal("add", op.Op);
        Assert.Equal("/a/b/c", op.Path);
        Assert.Null(op.From);
        Assert.Null(op.Value);
    }

    [Fact]
    public void Constructor_WithOpPathAndValue_SetsProperties()
    {
        var op = new PatchOperation("replace", "/a/b/c", (object)42);
        Assert.Equal("replace", op.Op);
        Assert.Equal("/a/b/c", op.Path);
        Assert.Equal(42, op.Value);
        Assert.Null(op.From);
    }

    [Fact]
    public void Constructor_WithOpFromAndPath_SetsProperties()
    {
        var op = new PatchOperation("move", "/source", "/dest");
        Assert.Equal("move", op.Op);
        Assert.Equal("/source", op.From);
        Assert.Equal("/dest", op.Path);
        Assert.Null(op.Value);
    }

    [Fact]
    public void Constructor_WithAllParams_SetsProperties()
    {
        var op = new PatchOperation("copy", "/source", "/dest", "value");
        Assert.Equal("copy", op.Op);
        Assert.Equal("/source", op.From);
        Assert.Equal("/dest", op.Path);
        Assert.Equal("value", op.Value);
    }

    [Fact]
    public void Record_Equality_SameValues_AreEqual()
    {
        var op1 = new PatchOperation("add", "/a", (object)"value");
        var op2 = new PatchOperation("add", "/a", (object)"value");
        Assert.Equal(op1, op2);
        Assert.Equal(op1.GetHashCode(), op2.GetHashCode());
    }

    [Fact]
    public void Record_Equality_DifferentValues_AreNotEqual()
    {
        var op1 = new PatchOperation("add", "/a", (object)"value1");
        var op2 = new PatchOperation("add", "/a", (object)"value2");
        Assert.NotEqual(op1, op2);
    }

    [Fact]
    public void Record_WithExpression_CreatesModifiedCopy()
    {
        var op1 = new PatchOperation("add", "/a", (object)"value");
		PatchOperation op2 = op1 with { Op = "replace" };
        Assert.Equal("replace", op2.Op);
        Assert.Equal("/a", op2.Path);
        Assert.Equal("value", op2.Value);
    }

    [Fact]
    public void JsonSerialization_SerializesOp()
    {
        var op = new PatchOperation("add", "/a/b", (object)"test");
        string json = JsonSerializer.Serialize(op, PatchOperationJsonContext.Default.PatchOperation);
        Assert.Contains("\"op\":\"add\"", json);
    }

    [Fact]
    public void JsonSerialization_SerializesPath()
    {
        var op = new PatchOperation("remove", "/a/b/c");
        string json = JsonSerializer.Serialize(op, PatchOperationJsonContext.Default.PatchOperation);
        Assert.Contains("\"path\":\"/a/b/c\"", json);
    }

    [Fact]
    public void JsonSerialization_OmitFrom_WhenNull()
    {
        var op = new PatchOperation("add", "/a", (object)"v");
        string json = JsonSerializer.Serialize(op, PatchOperationJsonContext.Default.PatchOperation);
        Assert.DoesNotContain("\"from\"", json);
    }

    [Fact]
    public void JsonSerialization_IncludesFrom_WhenPresent()
    {
        var op = new PatchOperation("move", "/source", "/dest");
        string json = JsonSerializer.Serialize(op, PatchOperationJsonContext.Default.PatchOperation);
        Assert.Contains("\"from\":\"/source\"", json);
    }

    [Fact]
    public void JsonSerialization_OmitValue_WhenNull()
    {
        var op = new PatchOperation("remove", "/a");
        string json = JsonSerializer.Serialize(op, PatchOperationJsonContext.Default.PatchOperation);
        Assert.DoesNotContain("\"value\"", json);
    }
}
