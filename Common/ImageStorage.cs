using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Processing;

namespace backend.Common;

/// <summary>
/// Saves and deletes product images under {media root}/products/ — the same folder Django used,
/// served at /media by the static files middleware in Program.cs.
///
/// Uploads are checked by their first bytes (file signature), not just the file name,
/// and saved under a new random name, so a client can't choose the path or file type.
///
/// Every upload is shrunk before saving (ImageSharp):
///   - at most 1200 px on the long side (smaller images keep their size),
///   - turned the right way up (phone photos store "rotate me" in their EXIF data),
///   - saved as JPEG quality 82 with no metadata (removes the phone's GPS location, camera info…),
///   - transparent PNG/WebP parts become white.
/// A 4 MB phone photo usually ends up around 150 KB: the store loads faster and WhatsApp
/// link previews show the picture (WhatsApp skips big images).
/// </summary>
public sealed class ImageStorage(string mediaRoot)
{
    public const long MaxBytes = 5 * 1024 * 1024; // 5 MB (the upload, before shrinking)
    public const int MaxSide = 1200;              // px, long side after shrinking
    private const int JpegQuality = 82;
    private const long MaxPixels = 50_000_000;    // refuse "decompression bombs" (tiny file, huge picture)
    private const string Folder = "products";

    public string MediaRoot => mediaRoot;

    public sealed record SaveResult(string? RelativePath, string? Error);

    /// <summary>Validates, shrinks and saves an upload. Returns the relative path ("products/abc.jpg") or an error message.</summary>
    public async Task<SaveResult> SaveAsync(IFormFile file, CancellationToken ct)
    {
        if (file.Length == 0) return new(null, "The file is empty.");
        if (file.Length > MaxBytes) return new(null, "The image must be 5 MB or smaller.");

        // Read the first bytes to find out what the file really is.
        var header = new byte[12];
        await using (var peek = file.OpenReadStream())
        {
            var read = await peek.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);
            if (read < header.Length) return new(null, "Only JPG, PNG or WebP images.");
        }
        if (DetectExtension(header) is null) return new(null, "Only JPG, PNG or WebP images.");

        var relativePath = NewRelativePath();
        await using var input = file.OpenReadStream();
        var error = await ShrinkAsync(input, FullPath(relativePath), ct);
        return error is null ? new(relativePath, null) : new(null, error);
    }

    /// <summary>
    /// Reads an image from <paramref name="input"/>, shrinks it (see the class comment) and writes a JPEG to
    /// <paramref name="outputPath"/>. Returns null when it worked, otherwise an error message (nothing is written).
    /// </summary>
    public static async Task<string?> ShrinkAsync(Stream input, string outputPath, CancellationToken ct)
    {
        if (!input.CanSeek) // we read it twice (size check, then decode)
        {
            var copy = new MemoryStream();
            await input.CopyToAsync(copy, ct);
            copy.Position = 0;
            input = copy;
        }

        try
        {
            // Check the picture size before decoding the whole thing.
            var info = await Image.IdentifyAsync(input, ct);
            if ((long)info.Width * info.Height > MaxPixels) return "The image is too large (too many pixels).";
            input.Position = 0;

            using var image = await Image.LoadAsync(input, ct);
            image.Mutate(x =>
            {
                x.AutoOrient();
                if (image.Width > MaxSide || image.Height > MaxSide)
                    x.Resize(new ResizeOptions { Mode = ResizeMode.Max, Size = new Size(MaxSide, MaxSide) });
                x.BackgroundColor(Color.White); // transparent parts → white (JPEG has no transparency)
            });

            // No location, camera or editing info in the saved file.
            image.Metadata.ExifProfile = null;
            image.Metadata.IptcProfile = null;
            image.Metadata.XmpProfile = null;

            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
            await image.SaveAsJpegAsync(outputPath, new JpegEncoder { Quality = JpegQuality }, ct);
            return null;
        }
        catch (Exception e) when (e is UnknownImageFormatException or InvalidImageContentException or NotSupportedException)
        {
            return "The image file is damaged or not a real JPG, PNG or WebP image.";
        }
    }

    /// <summary>A new random file name in the products folder: "products/3f2a….jpg".</summary>
    public static string NewRelativePath() => $"{Folder}/{Guid.NewGuid():N}.jpg";

    /// <summary>Full path on disk of a stored image ("products/abc.jpg" → "…/media/products/abc.jpg").</summary>
    public string FullPath(string relativePath) => Path.Combine(mediaRoot, Folder, Path.GetFileName(relativePath));

    /// <summary>Deletes a stored image. Ignores paths outside the products folder or missing files.</summary>
    public void Delete(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return;

        var folder = Path.GetFullPath(Path.Combine(mediaRoot, Folder)) + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(Path.Combine(mediaRoot, relativePath));
        if (!fullPath.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) return; // never leave the folder

        if (File.Exists(fullPath)) File.Delete(fullPath);
    }

    private static string? DetectExtension(byte[] h)
    {
        if (h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) return ".jpg";
        if (h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47) return ".png";
        // WebP: "RIFF" ???? "WEBP"
        if (h[0] == 'R' && h[1] == 'I' && h[2] == 'F' && h[3] == 'F' && h[8] == 'W' && h[9] == 'E' && h[10] == 'B' && h[11] == 'P')
            return ".webp";
        return null;
    }
}
