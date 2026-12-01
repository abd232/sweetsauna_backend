namespace backend.Common;

/// <summary>
/// Saves and deletes product images under {media root}/products/ — the same folder Django used,
/// served at /media by the static files middleware in Program.cs.
///
/// Uploads are checked by their first bytes (file signature), not just the file name,
/// and saved under a new random name, so a client can't choose the path or file type.
/// </summary>
public sealed class ImageStorage(string mediaRoot)
{
    public const long MaxBytes = 5 * 1024 * 1024; // 5 MB
    private const string Folder = "products";

    public sealed record SaveResult(string? RelativePath, string? Error);

    /// <summary>Validates and saves an upload. Returns the relative path ("products/abc.jpg") or an error message.</summary>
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

        var extension = DetectExtension(header);
        if (extension is null) return new(null, "Only JPG, PNG or WebP images.");

        var relativePath = $"{Folder}/{Guid.NewGuid():N}{extension}";
        var fullPath = Path.Combine(mediaRoot, Folder, Path.GetFileName(relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        await using var output = File.Create(fullPath);
        await file.CopyToAsync(output, ct);
        return new(relativePath, null);
    }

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
