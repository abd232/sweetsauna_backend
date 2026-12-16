using System.Globalization;
using System.Net;
using backend.Data;
using backend.Features.Shop;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace backend.Features.Catalog;

/// <summary>
/// GET /p/{id} — the product link we send on WhatsApp.
///
/// WhatsApp (and Facebook, Telegram…) don't run JavaScript, so they can't read the React product page.
/// This tiny page holds the "og:" tags they read to draw the preview card (image + name + price),
/// then sends real visitors straight on to the React page /product/{id}.
/// </summary>
[ApiController]
public class ProductShareController(AppDbContext db, IOptionsSnapshot<ShopOptions> options) : ControllerBase
{
    private const string SiteName = "Sweet Sauna";
    private const int MaxDescriptionLength = 200;

    [HttpGet("/p/{id:long}")]
    public async Task<IActionResult> Share(long id, CancellationToken ct)
    {
        var product = await ProductDetails.FindAsync(db, id, ct);
        if (product is null) return Redirect("/store"); // deleted product: show the store instead of an error

        var baseUrl = options.Value.PublicUrl is { Length: > 0 } url
            ? url.TrimEnd('/')
            : $"{Request.Scheme}://{Request.Host}";

        var name = product.ArabicName is { Length: > 0 } arabic ? arabic : product.Name;
        var price = (product.DiscountedPrice ?? product.Price).ToString("0.##", CultureInfo.InvariantCulture);
        var title = $"{name} — {price} ₪";
        var description = Shorten(product.Description) is { Length: > 0 } text ? text : SiteName;
        var pagePath = $"/product/{product.Id}";

        static string E(string value) => WebUtility.HtmlEncode(value);

        var imageTags = product.ImageUrl is null
            ? ""
            : $"""
                <meta property="og:image" content="{E(baseUrl + product.ImageUrl)}">
                <meta name="twitter:card" content="summary_large_image">
              """;

        var html = $"""
            <!doctype html>
            <html lang="ar" dir="rtl">
            <head>
              <meta charset="utf-8">
              <title>{E(title)}</title>
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <meta property="og:type" content="product">
              <meta property="og:site_name" content="{SiteName}">
              <meta property="og:title" content="{E(title)}">
              <meta property="og:description" content="{E(description)}">
              <meta property="og:url" content="{E(baseUrl + $"/p/{product.Id}")}">
              {imageTags}
              <meta http-equiv="refresh" content="0; url={E(pagePath)}">
              <script>location.replace({System.Text.Json.JsonSerializer.Serialize(pagePath)})</script>
            </head>
            <body>
              <a href="{E(pagePath)}">{E(name)}</a>
            </body>
            </html>
            """;

        return Content(html, "text/html; charset=utf-8");
    }

    /// <summary>First line-ish of the description, cut at about 200 characters for the preview.</summary>
    private static string Shorten(string description)
    {
        var text = string.Join(' ', description.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= MaxDescriptionLength ? text : text[..MaxDescriptionLength].TrimEnd() + "…";
    }
}
