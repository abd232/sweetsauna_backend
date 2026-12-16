namespace backend.Features.Shop;

/// <summary>
/// The "Shop" section of appsettings.json.
///   WhatsAppNumber: the shop's WhatsApp, international format without "+" or spaces (e.g. "970591234567").
///                   Empty = the WhatsApp buttons are hidden.
///   PublicUrl:      the site's public address (e.g. "https://sweetsauna.ps"), used for the absolute links
///                   inside WhatsApp link previews. Empty = the address the request came in on.
/// </summary>
public sealed class ShopOptions
{
    public const string Section = "Shop";

    public string WhatsAppNumber { get; set; } = "";
    public string PublicUrl { get; set; } = "";
}
