#nullable enable

namespace Smartstore.Imaging;

public static class IImageFactoryExtensions
{
    /// <summary>
    /// Checks whether an untrusted file is a raster image that the imaging library supports.
    /// Both the file extension and the actual content are checked. Vector formats like SVG are rejected.
    /// </summary>
    /// <param name="fileName">The original name of the file, including extension.</param>
    /// <param name="stream">The seekable file stream. Its position is restored after reading the image header.</param>
    /// <returns><c>true</c> if the extension is supported and the content is a known image format, <c>false</c> otherwise.</returns>
    public static async Task<bool> IsRasterImageAsync(this IImageFactory factory, string? fileName, Stream stream)
    {
        Guard.NotNull(factory);
        Guard.NotNull(stream);

        if (!factory.IsSupportedImage(Path.GetExtension(fileName) ?? string.Empty))
        {
            return false;
        }

        var position = stream.Position;

        try
        {
            return await factory.DetectInfoAsync(stream) != null;
        }
        finally
        {
            stream.Position = position;
        }
    }
}
