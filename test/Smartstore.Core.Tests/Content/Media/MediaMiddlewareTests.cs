using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using Smartstore.Collections;
using Smartstore.Core.Content.Media;
using Smartstore.Core.Content.Media.Imaging;
using Smartstore.Core.Content.Media.Storage;
using Smartstore.Core.Identity;
using Smartstore.Core.Security;
using Smartstore.Engine;
using Smartstore.Events;

namespace Smartstore.Core.Tests.Content.Media;

[TestFixture]
public class MediaMiddlewareTests
{
    const int FileId = 5;
    const string Markup = "<html><script>alert(1)</script></html>";

    [TestCase("xss.jpg", "xss.html", "image/jpeg")]
    [TestCase("xss.jpg", "xss.svg", "image/jpeg")]
    [TestCase("xss.bin", "xss.html", "application/octet-stream")]
    [TestCase("photo.png", "photo.png", "image/png")]
    [TestCase("manual.pdf", "manual.pdf", "application/pdf")]
    [TestCase("logo.svg", "logo.svg", "image/svg+xml")]
    [TestCase("viewer.html", "viewer.html", "text/html")]
    public async Task Serves_mime_type_of_stored_file(string storedName, string requestedName, string expectedMimeType)
    {
        var response = await RequestAsync(storedName, requestedName);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(200));
            Assert.That(response.ContentType, Is.EqualTo(expectedMimeType));
            Assert.That(response.Headers.XContentTypeOptions.ToString(), Is.EqualTo("nosniff"));
        });
    }

    private static async Task<HttpResponse> RequestAsync(string storedName, string requestedName)
    {
        var folder = new TreeNode<MediaFolderNode>(new MediaFolderNode { Id = 1, Name = "customer", Path = "customer" });
        var file = new MediaFile
        {
            Id = FileId,
            FolderId = 1,
            Name = storedName,
            Extension = Path.GetExtension(storedName).TrimStart('.'),
            Size = Markup.Length,
            UpdatedOnUtc = DateTime.UtcNow
        };

        var storageProvider = new Mock<IMediaStorageProvider>();
        storageProvider
            .Setup(x => x.OpenRead(file))
            .Returns(() => new MemoryStream(Encoding.UTF8.GetBytes(Markup)));

        var mediaService = new Mock<IMediaService>();
        mediaService.Setup(x => x.StorageProvider).Returns(storageProvider.Object);
        mediaService
            .Setup(x => x.GetFileByIdAsync(FileId, It.IsAny<MediaLoadFlags>()))
            .ReturnsAsync(() => new MediaFileInfo(file, mediaService.Object, Mock.Of<IMediaUrlGenerator>(), "customer"));

        var folderService = new Mock<IFolderService>();
        folderService.Setup(x => x.GetNodeByPath("customer")).Returns(folder);

        var workContext = new Mock<IWorkContext>();
        workContext.Setup(x => x.CurrentCustomer).Returns(new Customer());

        var storageConfiguration = new Mock<IMediaStorageConfiguration>();
        storageConfiguration.Setup(x => x.PublicPath).Returns("media/");

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMvcCore();
        services.AddSingleton(Mock.Of<IImageProcessor>());

        await using var serviceProvider = services.BuildServiceProvider();

        var context = new DefaultHttpContext { RequestServices = serviceProvider };
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = $"/media/{FileId}/customer/{requestedName}";
        context.Response.Body = new MemoryStream();

        var middleware = new MediaMiddleware(
            _ => Task.CompletedTask,
            Mock.Of<IApplicationContext>(),
            Mock.Of<IEventPublisher>(),
            storageConfiguration.Object);

        await middleware.Invoke(
            context,
            new MediaSettings(),
            new Lazy<IMediaService>(mediaService.Object),
            new Lazy<IFolderService>(folderService.Object),
            new Lazy<IPermissionService>(Mock.Of<IPermissionService>()),
            new Lazy<IWorkContext>(workContext.Object),
            new Lazy<MediaHelper>(new MediaHelper(folderService.Object)),
            new Lazy<IEnumerable<IMediaHandler>>([]),
            NullLogger<MediaMiddleware>.Instance);

        return context.Response;
    }
}
