using Microsoft.AspNetCore.Identity;

namespace backend.Data.Entities;

/// <summary>
/// A login account (ASP.NET Core Identity). Admins and, later, customers share this table;
/// only accounts with the "Admin" role can use the admin portal.
/// Identity already provides UserName, PasswordHash, PhoneNumber, lockout and 2FA fields.
/// </summary>
public class AppUser : IdentityUser<long>, ITimestamped
{
    /// <summary>Customer's full name (customers are added in a later phase).</summary>
    public string? FullName { get; set; }

    /// <summary>Customer's delivery address (later phase).</summary>
    public string? Address { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Role names.</summary>
public static class Roles
{
    public const string Admin = "Admin";
}
