using System.Threading.RateLimiting;
using backend.Data;
using backend.Data.Entities;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace backend.Features.Auth;

/// <summary>
/// All login / security settings in one place:
///   - ASP.NET Core Identity (hashed passwords, lockout, authenticator-app 2FA, recovery codes)
///   - session cookies (HttpOnly, Secure, SameSite=Strict, 8 hours)
///   - the "Admin" policy: Admin role AND signed in with a 2FA code
///   - anti-forgery (CSRF) tokens on every POST / PUT / DELETE
///   - rate limiting on the login endpoints
/// </summary>
public static class AuthSetup
{
    /// <summary>Policy used by every admin endpoint (see AdminControllerBase).</summary>
    public const string AdminPolicy = "Admin";

    /// <summary>Rate-limit policy for login / 2FA endpoints.</summary>
    public const string LoginRateLimit = "login";

    /// <summary>Header the frontend sends the anti-forgery token in.</summary>
    public const string CsrfHeader = "X-XSRF-TOKEN";

    /// <summary>Readable (non-HttpOnly) cookie that hands the anti-forgery token to the frontend.</summary>
    public const string CsrfCookie = "XSRF-TOKEN";

    public static IServiceCollection AddAppAuth(this IServiceCollection services)
    {
        services
            .AddIdentity<AppUser, IdentityRole<long>>(options =>
            {
                // Long passwords beat complicated rules: at least 12 characters, anything allowed.
                options.Password.RequiredLength = 12;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;

                // 5 wrong passwords or 2FA codes in a row → locked for 15 minutes.
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Lockout.AllowedForNewUsers = true;

                options.User.RequireUniqueEmail = false;
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();

        // The main session cookie.
        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = "sweet_sauna_session";
            ConfigureSecureCookie(options);
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = true;

            // This is an API: answer 401 / 403 instead of redirecting to a login page.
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
        });

        // The short-lived cookie that remembers "password OK, waiting for the 2FA code".
        services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme, options =>
        {
            ConfigureSecureCookie(options);
            options.ExpireTimeSpan = TimeSpan.FromMinutes(5);
        });

        services.AddAuthorizationBuilder()
            .AddPolicy(AdminPolicy, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(Roles.Admin)
                // Identity adds amr=mfa only when the sign-in included a 2FA (or recovery) code.
                .RequireClaim("amr", "mfa"));

        // CSRF protection: the frontend reads XSRF-TOKEN and sends it back in X-XSRF-TOKEN.
        services.AddAntiforgery(options =>
        {
            options.HeaderName = CsrfHeader;
            options.Cookie.Name = "sweet_sauna_csrf";
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
        });

        // Login / 2FA: max 5 tries per minute from one IP address.
        // NOTE (deploy): behind a reverse proxy, enable forwarded headers so this sees the real visitor IP.
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(LoginRateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1) }));

            // Customer phone / SMS-code endpoints: 10 per minute per IP. The hourly SMS limits
            // (3 per number, 10 per IP) are checked in CustomersController against the database.
            options.AddPolicy(Customers.CustomerAuth.SmsRateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
        });

        return services;
    }

    /// <summary>Adds the global "validate anti-forgery token on POST/PUT/DELETE" filter (CsrfValidationFilter).</summary>
    public static void AddCsrfValidation(this MvcOptions options) =>
        options.Filters.Add<CsrfValidationFilter>();

    private static void ConfigureSecureCookie(CookieAuthenticationOptions options)
    {
        options.Cookie.HttpOnly = true;                          // JavaScript can't read it
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always; // HTTPS only (localhost counts as secure)
        options.Cookie.SameSite = SameSiteMode.Strict;           // never sent by other websites
    }
}
