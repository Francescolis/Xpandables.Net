using System.Net.Mime;
using System.Rests;

namespace System.Rests.Tests;

public sealed class RestSettingsTests
{
    [Fact]
    public void Method_ShouldHaveAllValues()
    {
        Assert.Equal(0, (int)RestSettings.Method.GET);
        Assert.Equal(1, (int)RestSettings.Method.POST);
        Assert.Equal(2, (int)RestSettings.Method.PUT);
        Assert.Equal(3, (int)RestSettings.Method.DELETE);
        Assert.Equal(4, (int)RestSettings.Method.HEAD);
        Assert.Equal(5, (int)RestSettings.Method.PATCH);
        Assert.Equal(6, (int)RestSettings.Method.OPTIONS);
        Assert.Equal(7, (int)RestSettings.Method.TRACE);
        Assert.Equal(8, (int)RestSettings.Method.CONNECT);
    }

    [Fact]
    public void Location_ShouldBeFlagsEnum()
    {
        Assert.Equal(1, (int)RestSettings.Location.Body);
        Assert.Equal(2, (int)RestSettings.Location.Query);
        Assert.Equal(4, (int)RestSettings.Location.Path);
        Assert.Equal(8, (int)RestSettings.Location.Header);
        Assert.Equal(16, (int)RestSettings.Location.Cookie);
        Assert.Equal(32, (int)RestSettings.Location.BasicAuth);
    }

    [Fact]
    public void Location_CanBeCombined()
    {
		RestSettings.Location combined = RestSettings.Location.Body | RestSettings.Location.Query | RestSettings.Location.Header;
        Assert.True(combined.HasFlag(RestSettings.Location.Body));
        Assert.True(combined.HasFlag(RestSettings.Location.Query));
        Assert.True(combined.HasFlag(RestSettings.Location.Header));
    }

    [Fact]
    public void BodyFormat_ShouldHaveAllValues()
    {
        Assert.Equal(0, (int)RestSettings.BodyFormat.String);
        Assert.Equal(1, (int)RestSettings.BodyFormat.ByteArray);
        Assert.Equal(2, (int)RestSettings.BodyFormat.Multipart);
        Assert.Equal(3, (int)RestSettings.BodyFormat.Stream);
        Assert.Equal(4, (int)RestSettings.BodyFormat.FormUrlEncoded);
    }

    [Fact]
    public void ContentType_Constants_ShouldBeCorrect()
    {
        // R2: the media types System.Net.Mime.MediaTypeNames provides are no longer repeated here.
        Assert.Equal("image/apng", RestSettings.ContentType.Apng);
    }

    [Fact]
    public void ContentType_JsonHeader_ShouldContainExpectedValues()
    {
        Assert.Contains(MediaTypeNames.Application.Json, RestSettings.ContentType.JsonHeader);
        Assert.Contains("text/json", RestSettings.ContentType.JsonHeader);
        Assert.Contains("text/x-json", RestSettings.ContentType.JsonHeader);
        Assert.Contains("text/javascript", RestSettings.ContentType.JsonHeader);
        Assert.Contains("*+json", RestSettings.ContentType.JsonHeader);
    }

    [Fact]
    public void ContentType_XmlHeader_ShouldContainExpectedValues()
    {
        Assert.Contains(MediaTypeNames.Application.Xml, RestSettings.ContentType.XmlHeader);
        Assert.Contains("text/xml", RestSettings.ContentType.XmlHeader);
        Assert.Contains("*+xml", RestSettings.ContentType.XmlHeader);
        Assert.Contains("*", RestSettings.ContentType.XmlHeader);
    }

    [Fact]
    public void Operation_Constants_ShouldBeCorrect()
    {
        Assert.Equal("add", RestSettings.Operation.Add);
        Assert.Equal("remove", RestSettings.Operation.Remove);
        Assert.Equal("replace", RestSettings.Operation.Replace);
        Assert.Equal("move", RestSettings.Operation.Move);
        Assert.Equal("copy", RestSettings.Operation.Copy);
        Assert.Equal("test", RestSettings.Operation.Test);
    }

    [Fact]
    public void Patch_Add_ShouldCreateOperation()
    {
        IPatchOperation operation = RestSettings.Patch.Add("/a/b/c", "value");
        PatchOperation po = Assert.IsType<PatchOperation>(operation);
        Assert.Equal("add", po.Op);
        Assert.Equal("/a/b/c", po.Path);
        Assert.Equal("value", po.Value);
    }

    [Fact]
    public void Patch_Remove_ShouldCreateOperation()
    {
        IPatchOperation operation = RestSettings.Patch.Remove("/a/b/c");
        PatchOperation po = Assert.IsType<PatchOperation>(operation);
        Assert.Equal("remove", po.Op);
        Assert.Equal("/a/b/c", po.Path);
        Assert.Null(po.Value);
    }

    [Fact]
    public void Patch_Replace_ShouldCreateOperation()
    {
        IPatchOperation operation = RestSettings.Patch.Replace("/a/b/c", 42);
        PatchOperation po = Assert.IsType<PatchOperation>(operation);
        Assert.Equal("replace", po.Op);
        Assert.Equal("/a/b/c", po.Path);
        Assert.Equal(42, po.Value);
    }

    [Fact]
    public void Patch_Move_ShouldCreateOperation()
    {
        IPatchOperation operation = RestSettings.Patch.Move("/from", "/to");
        PatchOperation po = Assert.IsType<PatchOperation>(operation);
        Assert.Equal("move", po.Op);
        Assert.Equal("/from", po.From);
        Assert.Equal("/to", po.Path);
    }

    [Fact]
    public void Patch_Copy_ShouldCreateOperation()
    {
        IPatchOperation operation = RestSettings.Patch.Copy("/source", "/dest");
        PatchOperation po = Assert.IsType<PatchOperation>(operation);
        Assert.Equal("copy", po.Op);
        Assert.Equal("/source", po.From);
        Assert.Equal("/dest", po.Path);
    }

    [Fact]
    public void Patch_Test_ShouldCreateOperation()
    {
        IPatchOperation operation = RestSettings.Patch.Test("/a/b/c", "expected");
        PatchOperation po = Assert.IsType<PatchOperation>(operation);
        Assert.Equal("test", po.Op);
        Assert.Equal("/a/b/c", po.Path);
        Assert.Equal("expected", po.Value);
    }

    [Fact]
    public void Patch_Add_ShouldCreateWithNullPath()
    {
        var operation = (PatchOperation)RestSettings.Patch.Add(null!, "value");
        Assert.Null(operation.Path);
    }

    [Fact]
    public void Patch_Remove_ShouldCreateWithNullPath()
    {
        var operation = (PatchOperation)RestSettings.Patch.Remove(null!);
        Assert.Null(operation.Path);
    }

    [Fact]
    public void Patch_Replace_ShouldCreateWithNullPath()
    {
        var operation = (PatchOperation)RestSettings.Patch.Replace(null!, "value");
        Assert.Null(operation.Path);
    }
}
