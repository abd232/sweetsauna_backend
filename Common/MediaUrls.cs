namespace backend.Common;

public static class MediaUrls
{
    public const string RequestPath = "/media";

    /// <summary>
    /// Turns a stored relative path ("products/x.jpg") into a site-relative URL ("/media/products/x.jpg").
    /// Returns null when there is no image (Django's template would raise on .url here).
    /// </summary>
    public static string? ToUrl(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return null;
        var segments = relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.EscapeDataString);
        return $"{RequestPath}/{string.Join('/', segments)}";
    }
}
