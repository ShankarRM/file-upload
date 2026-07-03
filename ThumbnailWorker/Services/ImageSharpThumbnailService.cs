using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;

namespace ThumbnailWorker.Services;

public enum ThumbnailSize { Large = 1024, Small = 256, Xs = 64 }

public sealed class ImageSharpThumbnailService
{
    private static readonly HashSet<string> _imageTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg", "image/png", "image/gif", "image/webp", "image/bmp", "image/tiff"
    };

    public bool IsImage(string contentType) =>
        _imageTypes.Contains(contentType.Split(';')[0].Trim());

    public async Task<IReadOnlyDictionary<ThumbnailSize, MemoryStream>> GenerateAsync(
        Stream imageStream, CancellationToken cancellationToken)
    {
        using var image = await Image.LoadAsync(imageStream, cancellationToken);
        var result = new Dictionary<ThumbnailSize, MemoryStream>();

        foreach (var size in Enum.GetValues<ThumbnailSize>())
        {
            var thumb = image.Clone(ctx => ctx.Resize(new ResizeOptions
            {
                Size = new Size((int)size, (int)size),
                Mode = ResizeMode.Max
            }));

            var ms = new MemoryStream();
            await thumb.SaveAsJpegAsync(ms, cancellationToken);
            ms.Position = 0;
            result[size] = ms;
        }

        return result;
    }
}
