using System.Collections.Generic;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Moq;
using NUnit.Framework;
using Smartstore.Core.Content.Media;
using Smartstore.Core.Content.Media.Imaging;
using Smartstore.Imaging;

namespace Smartstore.Core.Tests.Content.Media;

[TestFixture]
public class ProcessImageQueryTests
{
    [TestCase("v", "7.0")]
    [TestCase("size", "abc")]
    [TestCase("m", "unknown")]
    public void Unsupported_request_tokens_do_not_trigger_processing(string name, string value)
    {
        var query = CreateQuery(name, value);

        Assert.That(query.Count, Is.EqualTo(0));
        Assert.That(query.NeedsProcessing(true), Is.False);
    }

    [Test]
    public void Supported_request_tokens_are_preserved()
    {
        var query = CreateQuery("size", "256");

        Assert.That(query.MaxSize, Is.EqualTo(256));
        Assert.That(query.NeedsProcessing(true), Is.True);
    }

    [Test]
    public void Request_colors_are_normalized()
    {
        Assert.That(CreateQuery("bg", "ff0000")["bg"].ToString(), Is.EqualTo("#ff0000"));
    }

    [Test]
    public void First_value_of_repeated_request_token_wins()
    {
        Assert.That(CreateQuery("size", new StringValues(["256", "512"])).MaxSize, Is.EqualTo(256));
    }

    [TestCase("ico", "v", false)]
    [TestCase("ico", "size", false)]
    [TestCase("ICO", "size", false)]
    [TestCase("png", "v", false)]
    [TestCase("png", "size", true)]
    public void Image_handler_never_processes_icons(string extension, string token, bool expected)
    {
        var factory = new Mock<IImageFactory>();
        factory.Setup(x => x.IsSupportedImage(It.IsAny<string>())).Returns(true);

        var processor = new Mock<IImageProcessor>();
        processor.Setup(x => x.Factory).Returns(factory.Object);

        var context = new MediaHandlerContext
        {
            PathData = new MediaPathData("test." + extension),
            ImageQuery = CreateQuery(token, "32")
        };

        Assert.That(new TestImageHandler(processor.Object).CanProcess(context), Is.EqualTo(expected));
    }

    private static ProcessImageQuery CreateQuery(string name, StringValues value)
        => new(null, new QueryCollection(new Dictionary<string, StringValues> { [name] = value }));

    private sealed class TestImageHandler(IImageProcessor processor) : ImageHandler(processor, null, null)
    {
        public bool CanProcess(MediaHandlerContext context)
            => IsProcessable(context);
    }
}
