using System.Security.Claims;
using backend.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace backend.Features.Customers;

/// <summary>
/// Customer sign-in (separate from the admin login):
///   - "Customer" cookie: remembers a phone/browser for 1 year (HttpOnly, Secure, SameSite=Strict).
///     It holds the customer id and the CustomerDevice id.
///   - On every request the device must still be active and the phone number not blocked;
///     otherwise the cookie is rejected (so logout / admin blocking take effect immediately).
///   - Between "SMS code OK" and "name + address entered" (new customers), a short-lived
///     encrypted cookie remembers the verified phone number (VerifiedPhoneCookie).
/// </summary>
public static class CustomerAuth
{
    public const string Scheme = "Customer";
    public const string Policy = "Customer";
    public const string CustomerIdClaim = "customer_id";
    public const string DeviceIdClaim = "device_id";

    /// <summary>Rate-limit policy for the phone / SMS endpoints.</summary>
    public const string SmsRateLimit = "sms";

    public static IServiceCollection AddCustomerAuth(this IServiceCollection services, IConfiguration config, IHostEnvironment env)
    {
        services.AddAuthentication()
            .AddCookie(Scheme, options =>
            {
                options.Cookie.Name = "sweet_sauna_customer";
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Strict;
                options.ExpireTimeSpan = TimeSpan.FromDays(365);
                options.SlidingExpiration = true;

                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
                options.Events.OnValidatePrincipal = ValidateDeviceAsync;
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(Policy, policy => policy
                .AddAuthenticationSchemes(Scheme)
                .RequireAuthenticatedUser()
                .RequireClaim(CustomerIdClaim));

        // SMS sender: Mocean when a token is configured; in development without a token, print to the console.
        if (!string.IsNullOrWhiteSpace(config["Mocean:ApiToken"]))
            services.AddHttpClient<ISmsSender, MoceanSmsSender>(c => c.Timeout = TimeSpan.FromSeconds(15));
        else if (env.IsDevelopment() || EF.IsDesignTime) // EF.IsDesignTime: `dotnet ef` tooling, sends nothing
            services.AddSingleton<ISmsSender, ConsoleSmsSender>();
        else
            throw new InvalidOperationException(
                "Missing Mocean:ApiToken. Set it with: dotnet user-secrets set \"Mocean:ApiToken\" \"<token>\" (or the Mocean__ApiToken env var).");

        services.AddScoped<VerifiedPhoneCookie>();
        return services;
    }

    /// <summary>Signs the customer in on this device (writes the 1-year cookie).</summary>
    public static Task SignInAsync(HttpContext http, long customerId, long deviceId)
    {
        var identity = new ClaimsIdentity(
            [new Claim(CustomerIdClaim, customerId.ToString()), new Claim(DeviceIdClaim, deviceId.ToString())],
            Scheme);
        return http.SignInAsync(Scheme, new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = true });
    }

    /// <summary>The signed-in customer's id and device id, or null (reads the Customer cookie).</summary>
    public static async Task<(long CustomerId, long DeviceId)?> CurrentAsync(HttpContext http)
    {
        var result = await http.AuthenticateAsync(Scheme);
        if (!result.Succeeded) return null;
        return Ids(result.Principal);
    }

    public static (long CustomerId, long DeviceId)? Ids(ClaimsPrincipal? user)
    {
        if (long.TryParse(user?.FindFirstValue(CustomerIdClaim), out var customerId)
            && long.TryParse(user?.FindFirstValue(DeviceIdClaim), out var deviceId))
            return (customerId, deviceId);
        return null;
    }

    /// <summary>Runs on every request with a Customer cookie: device still active? number not blocked?</summary>
    private static async Task ValidateDeviceAsync(CookieValidatePrincipalContext context)
    {
        var ids = Ids(context.Principal);
        var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();

        var device = ids is null
            ? null
            : await db.CustomerDevices.Include(d => d.Customer)
                .FirstOrDefaultAsync(d => d.Id == ids.Value.DeviceId && d.CustomerId == ids.Value.CustomerId);

        var blocked = device is not null
            && await db.BlockedPhoneNumbers.AnyAsync(b => b.PhoneNumber == device.Customer.PhoneNumber);

        if (device is null || device.RevokedAt is not null || blocked)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(Scheme);
            return;
        }

        // Remember when this device was last used (at most once an hour, to keep writes low).
        if (DateTime.UtcNow - device.LastSeenAt > TimeSpan.FromHours(1))
        {
            device.LastSeenAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
    }
}

/// <summary>
/// Short-lived (15 min) encrypted cookie: "this browser proved it owns phone X with an SMS code".
/// Used only between the SMS step and the name + address step for new customers.
/// </summary>
public sealed class VerifiedPhoneCookie(IDataProtectionProvider protection)
{
    private const string Name = "sweet_sauna_phone";
    private readonly ITimeLimitedDataProtector protector =
        protection.CreateProtector("Customers.VerifiedPhone").ToTimeLimitedDataProtector();

    public void Set(HttpResponse response, string phoneNumber) =>
        response.Cookies.Append(Name, protector.Protect(phoneNumber, TimeSpan.FromMinutes(15)), new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            MaxAge = TimeSpan.FromMinutes(15),
        });

    public string? Get(HttpRequest request)
    {
        if (!request.Cookies.TryGetValue(Name, out var value)) return null;
        try
        {
            return protector.Unprotect(value);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null; // expired or tampered
        }
    }

    public void Clear(HttpResponse response) => response.Cookies.Delete(Name);
}
