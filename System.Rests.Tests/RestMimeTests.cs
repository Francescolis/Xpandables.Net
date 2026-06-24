using System.Rests;

namespace System.Rests.Tests;

public sealed class RestMimeTests
{
    private readonly IRestMime _mime = new RestMime();

    [Fact]
    public void GetMimeType_JsonExtension_ReturnsApplicationJson()
    {
        string? result = _mime.GetMimeType("file.json");
        Assert.Equal("application/json", result);
    }

    [Fact]
    public void GetMimeType_HtmlExtension_ReturnsTextHtml()
    {
        string? result = _mime.GetMimeType("index.html");
        Assert.Equal("text/html", result);
    }

    [Fact]
    public void GetMimeType_PdfExtension_ReturnsApplicationPdf()
    {
        string? result = _mime.GetMimeType("document.pdf");
        Assert.Equal("application/pdf", result);
    }

    [Fact]
    public void GetMimeType_PngExtension_ReturnsImagePng()
    {
        string? result = _mime.GetMimeType("image.png");
        Assert.Equal("image/png", result);
    }

    [Fact]
    public void GetMimeType_JpgExtension_ReturnsImageJpeg()
    {
        string? result = _mime.GetMimeType("photo.jpg");
        Assert.Equal("image/jpeg", result);
    }

    [Fact]
    public void GetMimeType_TxtExtension_ReturnsTextPlain()
    {
        string? result = _mime.GetMimeType("readme.txt");
        Assert.Equal("text/plain", result);
    }

    [Fact]
    public void GetMimeType_XmlExtension_ReturnsTextXml()
    {
        string? result = _mime.GetMimeType("data.xml");
        Assert.Equal("text/xml", result);
    }

    [Fact]
    public void GetMimeType_ZipExtension_ReturnsApplicationXZipCompressed()
    {
        string? result = _mime.GetMimeType("archive.zip");
        Assert.Equal("application/x-zip-compressed", result);
    }

    [Fact]
    public void GetMimeType_CssExtension_ReturnsTextCss()
    {
        string? result = _mime.GetMimeType("style.css");
        Assert.Equal("text/css", result);
    }

    [Fact]
    public void GetMimeType_JsExtension_ReturnsTextJavascript()
    {
        string? result = _mime.GetMimeType("script.js");
        Assert.Equal("text/javascript", result);
    }

    [Fact]
    public void GetMimeType_UnknownExtension_ReturnsNull()
    {
        string? result = _mime.GetMimeType("file.xyz");
        Assert.Null(result);
    }

    [Fact]
    public void GetMimeType_NoExtension_ReturnsNull()
    {
        string? result = _mime.GetMimeType("file");
        Assert.Null(result);
    }

    [Fact]
    public void GetMimeType_NullPath_ReturnsNull()
    {
        string? result = _mime.GetMimeType(null!);
        Assert.Null(result);
    }

    [Fact]
    public void GetMimeType_EmptyPath_ReturnsNull()
    {
        string? result = _mime.GetMimeType("");
        Assert.Null(result);
    }

    [Fact]
    public void GetMimeType_WhiteSpace_ReturnsNull()
    {
        string? result = _mime.GetMimeType("   ");
        Assert.Null(result);
    }

    [Fact]
    public void GetMimeType_ExtensionCaseInsensitive_ReturnsMimeType()
    {
        string? result = _mime.GetMimeType("file.json");
        Assert.Equal("application/json", result);
    }

    [Fact]
    public void GetMimeType_PathWithDirectory_ReturnsMimeType()
    {
        string? result = _mime.GetMimeType(@"C:\Files\document.pdf");
        Assert.Equal("application/pdf", result);
    }

    [Fact]
    public void GetMimeType_RelativePath_ReturnsMimeType()
    {
        string? result = _mime.GetMimeType("images/photo.jpeg");
        Assert.Equal("image/jpeg", result);
    }

    [Fact]
    public void GetMimeType_SvgExtension_ReturnsImageSvgXml()
    {
        string? result = _mime.GetMimeType("graphic.svg");
        Assert.Equal("image/svg+xml", result);
    }

    [Fact]
    public void GetMimeType_WebpExtension_ReturnsImageWebp()
    {
        string? result = _mime.GetMimeType("image.webp");
        Assert.Equal("image/webp", result);
    }

    [Fact]
    public void GetMimeType_GifExtension_ReturnsImageGif()
    {
        string? result = _mime.GetMimeType("animation.gif");
        Assert.Equal("image/gif", result);
    }

    [Fact]
    public void GetMimeType_CsvExtension_ReturnsTextCsv()
    {
        string? result = _mime.GetMimeType("data.csv");
        Assert.Equal("text/csv", result);
    }

    [Fact]
    public void GetMimeType_Mp3Extension_ReturnsAudioMpeg()
    {
        string? result = _mime.GetMimeType("audio.mp3");
        Assert.Equal("audio/mpeg", result);
    }

    [Fact]
    public void GetMimeType_Mp4Extension_ReturnsVideoMp4()
    {
        string? result = _mime.GetMimeType("video.mp4");
        Assert.Equal("video/mp4", result);
    }

    [Fact]
    public void GetMimeType_Woff2Extension_ReturnsFontWoff2()
    {
        string? result = _mime.GetMimeType("font.woff2");
        Assert.Equal("font/woff2", result);
    }

    [Fact]
    public void GetMimeType_MarkdownExtension_ReturnsTextMarkdown()
    {
        string? result = _mime.GetMimeType("readme.md");
        Assert.Equal("text/markdown", result);
    }
}
