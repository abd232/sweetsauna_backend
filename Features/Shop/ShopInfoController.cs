using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace backend.Features.Shop;

public sealed record ShopInfoDto(string? WhatsAppNumber);

[ApiController]
[Route("api/shop-info")]
public class ShopInfoController(IOptionsSnapshot<ShopOptions> options) : ControllerBase
{
    /// <summary>Public shop details the website needs (the WhatsApp number for the WhatsApp buttons).</summary>
    [HttpGet]
    public ShopInfoDto Get()
    {
        // Keep digits only, so "+970 59-123 4567" in the settings still makes a valid wa.me link.
        var digits = new string(options.Value.WhatsAppNumber.Where(char.IsAsciiDigit).ToArray());
        return new ShopInfoDto(digits.Length > 0 ? digits : null);
    }
}
