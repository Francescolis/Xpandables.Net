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

    [Fact] // three string arguments once bound to (op, from, path) and built an operation without its value
    public void PatchOperation_HasOneConstructor_TheOperationAndThePath()
    {
        Reflection.ConstructorInfo constructor = Assert.Single(typeof(PatchOperation).GetConstructors());
        Assert.Equal(["op", "path"], constructor.GetParameters().Select(parameter => parameter.Name));
    }

    [Fact]
    public void Patch_Replace_WithAStringValue_SetsTheValue()
    {
        var op = Assert.IsType<PatchOperation>(RestSettings.Patch.Replace("/name", "Jane"));
        Assert.Equal(("replace", "/name", null, (object?)"Jane"), (op.Op, op.Path, op.From, op.Value));
    }

    [Fact] // read back through the generated metadata: the constructor takes op and path, the initializers the rest
    public void JsonRoundTrip_KeepsFromAndValue()
    {
        Collection<PatchOperation> operations =
        [
            (PatchOperation)RestSettings.Patch.Move("/source", "/dest"),
            (PatchOperation)RestSettings.Patch.Replace("/name", "Jane"),
        ];

        string json = JsonSerializer.Serialize(operations, PatchOperationJsonContext.Default.CollectionPatchOperation);
        Collection<PatchOperation> read = JsonSerializer.Deserialize(json, PatchOperationJsonContext.Default.CollectionPatchOperation)!;

        Assert.Equal(("move", "/dest", "/source"), (read[0].Op, read[0].Path, read[0].From));
        Assert.Equal(("replace", "/name"), (read[1].Op, read[1].Path));
        Assert.Equal("Jane", Assert.IsType<JsonElement>(read[1].Value).GetString());
    }

    [Fact]
    public void Patch_Move_SetsTheSource()
    {
        var op = Assert.IsType<PatchOperation>(RestSettings.Patch.Move("/source", "/dest"));
        Assert.Equal(("move", "/dest", "/source", (object?)null), (op.Op, op.Path, op.From, op.Value));
    }

    [Fact]
    public void Constructor_WithOpPathAndValue_SetsProperties()
    {
        var op = new PatchOperation("replace", "/a/b/c") { Value = 42 };
        Assert.Equal("replace", op.Op);
        Assert.Equal("/a/b/c", op.Path);
        Assert.Equal(42, op.Value);
        Assert.Null(op.From);
    }

    [Fact]
    public void Constructor_WithOpFromAndPath_SetsProperties()
    {
        var op = new PatchOperation("move", "/dest") { From = "/source" };
        Assert.Equal("move", op.Op);
        Assert.Equal("/source", op.From);
        Assert.Equal("/dest", op.Path);
        Assert.Null(op.Value);
    }

    [Fact]
    public void Constructor_WithAllParams_SetsProperties()
    {
        var op = new PatchOperation("copy", "/dest") { From = "/source", Value = "value" };
        Assert.Equal("copy", op.Op);
        Assert.Equal("/source", op.From);
        Assert.Equal("/dest", op.Path);
        Assert.Equal("value", op.Value);
    }

    [Fact]
    public void Record_Equality_SameValues_AreEqual()
    {
        var op1 = new PatchOperation("add", "/a") { Value = "value" };
        var op2 = new PatchOperation("add", "/a") { Value = "value" };
        Assert.Equal(op1, op2);
        Assert.Equal(op1.GetHashCode(), op2.GetHashCode());
    }

    [Fact]
    public void Record_Equality_DifferentValues_AreNotEqual()
    {
        var op1 = new PatchOperation("add", "/a") { Value = "value1" };
        var op2 = new PatchOperation("add", "/a") { Value = "value2" };
        Assert.NotEqual(op1, op2);
    }

    [Fact]
    public void Record_WithExpression_CreatesModifiedCopy()
    {
        var op1 = new PatchOperation("add", "/a") { Value = "value" };
		PatchOperation op2 = op1 with { Op = "replace" };
        Assert.Equal("replace", op2.Op);
        Assert.Equal("/a", op2.Path);
        Assert.Equal("value", op2.Value);
    }

    [Fact]
    public void JsonSerialization_SerializesOp()
    {
        var op = new PatchOperation("add", "/a/b") { Value = "test" };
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
        var op = new PatchOperation("add", "/a") { Value = "v" };
        string json = JsonSerializer.Serialize(op, PatchOperationJsonContext.Default.PatchOperation);
        Assert.DoesNotContain("\"from\"", json);
    }

    [Fact]
    public void JsonSerialization_IncludesFrom_WhenPresent()
    {
        var op = new PatchOperation("move", "/dest") { From = "/source" };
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
