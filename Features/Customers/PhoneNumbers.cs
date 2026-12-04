using System.Text.RegularExpressions;

namespace backend.Features.Customers;

/// <summary>
/// Israeli and Palestinian mobile numbers. Everything is stored in ONE local form:
/// 10 digits starting with 05, e.g. "0501234567". So "+972 50-123-4567", "972501234567"
/// and "050 123 4567" are all the same number and can't be registered twice.
/// </summary>
public static partial class PhoneNumbers
{
    /// <summary>Returns the normalized number, or null if it isn't a valid 05X mobile number.</summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;

        var digits = NonDigits().Replace(input, "");
        // International form: 972 / 970 + 9 digits (without the leading 0) → local 0 + 9 digits.
        if (digits.Length == 12 && (digits.StartsWith("972") || digits.StartsWith("970")))
            digits = "0" + digits[3..];
        // Some people type 00972...
        else if (digits.Length == 14 && (digits.StartsWith("00972") || digits.StartsWith("00970")))
            digits = "0" + digits[5..];

        return LocalMobile().IsMatch(digits) ? digits : null;
    }

    /// <summary>
    /// The number with country code for sending SMS (no "+"), e.g. "972501234567".
    /// Palestinian operators (Jawwal 059, Ooredoo 056) use +970; other 05X numbers use +972.
    /// </summary>
    public static string ToInternational(string normalized)
    {
        var country = normalized.StartsWith("059") || normalized.StartsWith("056") ? "970" : "972";
        return country + normalized[1..];
    }

    [GeneratedRegex(@"\D")]
    private static partial Regex NonDigits();

    [GeneratedRegex(@"^05\d{8}$")]
    private static partial Regex LocalMobile();
}
