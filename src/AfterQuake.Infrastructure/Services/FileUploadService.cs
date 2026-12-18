using AfterQuake.Application.Interfaces;
using Microsoft.AspNetCore.Hosting;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Processing;

namespace AfterQuake.Infrastructure.Services;

public class FileUploadService : IFileUploadService
{
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp" };
    private const long MaxFileSize = 5 * 1024 * 1024;
    private const int MaxSourceDimension = 12_000;
    private const int MaxWidth = 800;
    private const int ThumbnailSize = 150;

    private readonly string _uploadsPath;

    public FileUploadService(IWebHostEnvironment env)
    {
        var webRoot = env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot");
        _uploadsPath = Path.GetFullPath(Path.Combine(webRoot, "uploads", "photos"));
        Directory.CreateDirectory(_uploadsPath);
    }

    /// <exception cref="InvalidOperationException">The file is not an acceptable image.</exception>
    public async Task<string> UploadAsync(Stream fileStream, string fileName)
    {
        var ext = Path.GetExtension(fileName);
        if (!AllowedExtensions.Contains(ext))
            throw new InvalidOperationException("Formato no permitido. Usa JPG, PNG o WEBP.");

        if (fileStream.CanSeek && fileStream.Length > MaxFileSize)
            throw new InvalidOperationException("La imagen supera el tamaño máximo de 5 MB.");

        if (fileStream.CanSeek)
            fileStream.Position = 0;

        Image image;
        try
        {
            // Check the header first: a tiny file can declare gigantic dimensions and
            // exhaust memory when decoded.
            var info = await Image.IdentifyAsync(fileStream);
            if (info.Width > MaxSourceDimension || info.Height > MaxSourceDimension)
                throw new InvalidOperationException("La imagen es demasiado grande.");
            fileStream.Position = 0;
            image = await Image.LoadAsync(fileStream);
        }
        catch (Exception ex) when (ex is UnknownImageFormatException or InvalidImageContentException or NotSupportedException)
        {
            throw new InvalidOperationException("El archivo no es una imagen válida.", ex);
        }

        using (image)
        {
            // Apply the camera rotation, then drop all metadata: EXIF can include the GPS
            // position where the photo was taken, which must not be published.
            image.Mutate(x => x.AutoOrient());
            image.Metadata.ExifProfile = null;
            image.Metadata.IptcProfile = null;
            image.Metadata.XmpProfile = null;

            if (image.Width > MaxWidth)
            {
                var ratio = (double)MaxWidth / image.Width;
                image.Mutate(x => x.Resize(MaxWidth, Math.Max(1, (int)(image.Height * ratio))));
            }

            var uniqueName = $"{Guid.NewGuid()}.jpg";
            await image.SaveAsJpegAsync(Path.Combine(_uploadsPath, uniqueName), new JpegEncoder { Quality = 75 });

            using (var thumbnail = image.Clone(ctx => ctx.Resize(new ResizeOptions { Size = new Size(ThumbnailSize, ThumbnailSize), Mode = ResizeMode.Crop })))
            {
                await thumbnail.SaveAsJpegAsync(Path.Combine(_uploadsPath, $"thumb_{uniqueName}"), new JpegEncoder { Quality = 75 });
            }

            return $"/uploads/photos/{uniqueName}";
        }
    }

    public Task<bool> DeleteAsync(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            return Task.FromResult(false);

        var fileName = Path.GetFileName(relativePath);
        var fullPath = Path.GetFullPath(Path.Combine(_uploadsPath, fileName));

        if (!fullPath.StartsWith(_uploadsPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(false);

        var thumbnailPath = Path.Combine(_uploadsPath, $"thumb_{fileName}");

        if (File.Exists(fullPath)) File.Delete(fullPath);
        if (File.Exists(thumbnailPath)) File.Delete(thumbnailPath);

        return Task.FromResult(true);
    }
}
