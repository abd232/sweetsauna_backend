using backend.Common;
using backend.Data;
using Microsoft.EntityFrameworkCore;
using SixLabors.ImageSharp;

namespace backend.Features.Admin;

/// <summary>
/// One-time server command that shrinks the product images uploaded before uploads were shrunk automatically:
///
///   dotnet run -- shrink-images
///
/// Each product image is shrunk the same way as a new upload (ImageStorage.ShrinkAsync: max 1200 px, JPEG, no metadata),
/// saved under a new name, and the product is pointed at it. The original file is moved to
/// media/products-originals/ as a backup (delete that folder yourself once the shop looks right).
/// Images that are already small JPEGs are left alone, so running it twice is safe.
/// </summary>
public static class ShrinkImagesCommand
{
    private const long SmallEnoughBytes = 300 * 1024;
    private const string BackupFolder = "products-originals";

    public static async Task<int> RunAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var images = scope.ServiceProvider.GetRequiredService<ImageStorage>();
        var backupDir = Path.Combine(images.MediaRoot, BackupFolder);

        var products = await db.Products.Where(p => p.ImagePath != null).OrderBy(p => p.Id).ToListAsync();
        int shrunk = 0, skipped = 0, failed = 0;
        long before = 0, after = 0;

        foreach (var product in products)
        {
            var oldPath = images.FullPath(product.ImagePath!);
            var label = $"#{product.Id} {product.Name}";
            if (!File.Exists(oldPath))
            {
                Console.WriteLine($"  {label}: file missing ({product.ImagePath}) — skipped");
                failed++;
                continue;
            }

            var oldSize = new FileInfo(oldPath).Length;
            if (await IsSmallEnoughAsync(oldPath, oldSize))
            {
                Console.WriteLine($"  {label}: already small ({oldSize / 1024} KB) — skipped");
                skipped++;
                continue;
            }

            var newRelative = ImageStorage.NewRelativePath();
            var newPath = images.FullPath(newRelative);
            string? error;
            await using (var input = File.OpenRead(oldPath))
                error = await ImageStorage.ShrinkAsync(input, newPath, CancellationToken.None);
            if (error is not null)
            {
                Console.WriteLine($"  {label}: {error} — skipped");
                failed++;
                continue;
            }

            product.ImagePath = newRelative;
            await db.SaveChangesAsync(); // point the product at the new file before moving the old one

            Directory.CreateDirectory(backupDir);
            File.Move(oldPath, Path.Combine(backupDir, Path.GetFileName(oldPath)), overwrite: true);

            var newSize = new FileInfo(newPath).Length;
            before += oldSize;
            after += newSize;
            shrunk++;
            Console.WriteLine($"  {label}: {oldSize / 1024} KB → {newSize / 1024} KB");
        }

        Console.WriteLine();
        Console.WriteLine($"Shrunk {shrunk}, already small {skipped}, problems {failed}.");
        if (shrunk > 0)
        {
            Console.WriteLine($"Total {before / 1024} KB → {after / 1024} KB. Originals are in {backupDir}");
        }
        return failed > 0 ? 1 : 0;
    }

    /// <summary>A JPEG of at most 1200 px and 300 KB doesn't need shrinking.</summary>
    private static async Task<bool> IsSmallEnoughAsync(string path, long size)
    {
        if (size > SmallEnoughBytes || !path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            var info = await Image.IdentifyAsync(path);
            return info.Width <= ImageStorage.MaxSide && info.Height <= ImageStorage.MaxSide;
        }
        catch (Exception e) when (e is UnknownImageFormatException or InvalidImageContentException)
        {
            return false; // let ShrinkAsync report it
        }
    }
}
