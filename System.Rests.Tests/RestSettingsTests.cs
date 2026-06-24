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
    public void DataFormat_ShouldHaveAllValues()
    {
        Assert.Equal(0, (int)RestSettings.DataFormat.Json);
        Assert.Equal(1, (int)RestSettings.DataFormat.Xml);
        Assert.Equal(2, (int)RestSettings.DataFormat.Pdf);
        Assert.Equal(3, (int)RestSettings.DataFormat.Jpeg);
        Assert.Equal(4, (int)RestSettings.DataFormat.Png);
        Assert.Equal(5, (int)RestSettings.DataFormat.Text);
        Assert.Equal(6, (int)RestSettings.DataFormat.Multipart);
        Assert.Equal(7, (int)RestSettings.DataFormat.None);
    }

    [Fact]
    public void ContentType_Constants_ShouldBeCorrect()
    {
        Assert.Equal("application/json", RestSettings.ContentType.Json);
        Assert.Equal("application/json-patch+json", RestSettings.ContentType.JsonPatch);
        Assert.Equal("application/problem+json", RestSettings.ContentType.JsonProblem);
        Assert.Equal("application/xml", RestSettings.ContentType.Xml);
        Assert.Equal("image/jpeg", RestSettings.ContentType.Jpeg);
        Assert.Equal("image/png", RestSettings.ContentType.Png);
        Assert.Equal("image/apng", RestSettings.ContentType.Apng);
        Assert.Equal("image/gif", RestSettings.ContentType.Gif);
        Assert.Equal("image/svg+xml", RestSettings.ContentType.Svg);
        Assert.Equal("image/webp", RestSettings.ContentType.Webp);
        Assert.Equal("application/pdf", RestSettings.ContentType.Pdf);
        Assert.Equal("application/zip", RestSettings.ContentType.Zip);
        Assert.Equal("text/plain", RestSettings.ContentType.TextPlain);
        Assert.Equal("text/html", RestSettings.ContentType.TextHtml);
        Assert.Equal("text/xml", RestSettings.ContentType.TextXml);
        Assert.Equal("text/css", RestSettings.ContentType.TextCss);
        Assert.Equal("text/javascript", RestSettings.ContentType.TextJavascript);
        Assert.Equal("multipart/byteranges", RestSettings.ContentType.MultipartByteRanges);
        Assert.Equal("multipart/form-data", RestSettings.ContentType.MultipartFormData);
        Assert.Equal("application/x-www-form-urlencoded", RestSettings.ContentType.FormUrlEncoded);
        Assert.Equal("application/octet-stream", RestSettings.ContentType.OctetStream);
    }

    [Fact]
    public void ContentType_DataFormats_ShouldMapCorrectly()
    {
        Assert.Equal(RestSettings.ContentType.Xml, RestSettings.ContentType.DataFormats[RestSettings.DataFormat.Xml]);
        Assert.Equal(RestSettings.ContentType.Json, RestSettings.ContentType.DataFormats[RestSettings.DataFormat.Json]);
        Assert.Equal(RestSettings.ContentType.Jpeg, RestSettings.ContentType.DataFormats[RestSettings.DataFormat.Jpeg]);
        Assert.Equal(RestSettings.ContentType.MultipartFormData, RestSettings.ContentType.DataFormats[RestSettings.DataFormat.Multipart]);
        Assert.Equal(RestSettings.ContentType.Pdf, RestSettings.ContentType.DataFormats[RestSettings.DataFormat.Pdf]);
        Assert.Equal(RestSettings.ContentType.Png, RestSettings.ContentType.DataFormats[RestSettings.DataFormat.Png]);
        Assert.Equal(RestSettings.ContentType.TextPlain, RestSettings.ContentType.DataFormats[RestSettings.DataFormat.Text]);
    }

    [Fact]
    public void ContentType_JsonHeader_ShouldContainExpectedValues()
    {
        Assert.Contains(RestSettings.ContentType.Json, RestSettings.ContentType.JsonHeader);
        Assert.Contains("text/json", RestSettings.ContentType.JsonHeader);
        Assert.Contains("text/x-json", RestSettings.ContentType.JsonHeader);
        Assert.Contains("text/javascript", RestSettings.ContentType.JsonHeader);
        Assert.Contains("*+json", RestSettings.ContentType.JsonHeader);
    }

    [Fact]
    public void ContentType_XmlHeader_ShouldContainExpectedValues()
    {
        Assert.Contains(RestSettings.ContentType.Xml, RestSettings.ContentType.XmlHeader);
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
