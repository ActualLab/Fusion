#if !NETFRAMEWORK
using ActualLab.Fusion.Server.Internal;
using Microsoft.AspNetCore.Http;

namespace ActualLab.Fusion.Tests.Server;

public class HttpRequestExtTest
{
    [Theory]
    [InlineData("application/json", true, "")]
    [InlineData("application/json; charset=utf-8", true, "utf-8")]
    [InlineData("APPLICATION/JSON", true, "")]
    [InlineData("application/ld+json; charset=utf-16", true, "utf-16")]
    [InlineData("text/plain", false, "")]
    [InlineData("application/xml", false, "")]
    [InlineData("not a media type", false, "")]
    [InlineData(null, false, "")]
    public void HasJsonContentTypeShouldMatchJsonAndJsonSuffixTypes(
        string? contentType, bool expected, string expectedCharset)
    {
        // arrange
        var request = new DefaultHttpContext().Request;
        request.ContentType = contentType;

        // act
        var isJson = request.HasJsonContentType(out var charset);
        var isJsonWithoutCharset = HttpRequestExt.HasJsonContentType(request);

        // assert
        isJson.Should().Be(expected);
        isJsonWithoutCharset.Should().Be(expected);
        charset.ToString().Should().Be(expectedCharset);
    }
}
#endif
