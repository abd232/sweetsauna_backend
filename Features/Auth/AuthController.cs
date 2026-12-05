using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using backend.Data.Entities;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace backend.Features.Auth;

/// <summary>
/// Login for the admin portal.
///
/// Flow:
///   1. GET  /api/auth/csrf                 → sets the XSRF-TOKEN cookie (needed for every POST)
///   2. POST /api/auth/admin/login          {userName, password}
///        → { status: "twoFactor" }  : enter the 6-digit code next
///        → { status: "setup" }      : first login, set up the authenticator app
///   3a. POST /api/auth/admin/2fa           {code} or {recoveryCode} → signed in
///   3b. GET  /api/auth/admin/2fa/setup     → key + otpauth link (QR code)
///       POST /api/auth/admin/2fa/setup     {code} → 2FA on, signed in, returns recovery codes (shown once)
///   GET  /api/auth/me                      → who is signed in
///   POST /api/auth/logout
///
/// After any sign-in / sign-out the frontend calls /api/auth/csrf again (the token is tied to the user).
/// Wrong credentials always give the same message, so attackers can't tell which part was wrong.
/// </summary>
[ApiController]
[Route("api/auth")]
public class AuthController(
    SignInManager<AppUser> signIn,
    UserManager<AppUser> users,
    IAntiforgery antiforgery,
    ILogger<AuthController> log) : ControllerBase
{
    private const string Issuer = "Sweet Sauna";
    private const string InvalidLogin = "Wrong username or password.";

    public sealed record LoginRequest([Required] string UserName, [Required] string Password);
    public sealed record TwoFactorRequest(string? Code, string? RecoveryCode);
    public sealed record SetupConfirmRequest([Required] string Code);

    /// <summary>Hands the frontend a fresh anti-forgery token in the XSRF-TOKEN cookie.</summary>
    [HttpGet("csrf")]
    public IActionResult Csrf()
    {
        AntiforgeryTokenSet tokens;
        using (AnonymousScope.For(HttpContext)) // not tied to the signed-in user (see CsrfValidationFilter)
            tokens = antiforgery.GetAndStoreTokens(HttpContext);
        Response.Cookies.Append(AuthSetup.CsrfCookie, tokens.RequestToken!, new CookieOptions
        {
            HttpOnly = false, // the frontend must read it to send it back in the header
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
        });
        return NoContent();
    }

    /// <summary>Who is signed in. isAdmin is true only for an Admin who passed 2FA.</summary>
    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        if (User.Identity?.IsAuthenticated != true) return Ok(new { isAuthenticated = false });

        var user = await users.GetUserAsync(User);
        if (user is null) return Ok(new { isAuthenticated = false });

        var isAdminRole = User.IsInRole(Roles.Admin);
        var usedTwoFactor = User.HasClaim("amr", "mfa");
        return Ok(new
        {
            isAuthenticated = true,
            userName = user.UserName,
            isAdmin = isAdminRole && usedTwoFactor,
            needsTwoFactorSetup = isAdminRole && !user.TwoFactorEnabled,
        });
    }

    [HttpPost("admin/login")]
    [EnableRateLimiting(AuthSetup.LoginRateLimit)]
    public async Task<IActionResult> AdminLogin(LoginRequest request)
    {
        var user = await users.FindByNameAsync(request.UserName.Trim());
        // Only admins can log in here. Same answer as a wrong password, so this reveals nothing.
        if (user is null || !await users.IsInRoleAsync(user, Roles.Admin))
        {
            log.LogWarning("Admin login failed for unknown/non-admin user {UserName}", request.UserName);
            return Unauthorized(Problem(InvalidLogin));
        }

        var result = await signIn.PasswordSignInAsync(user, request.Password, isPersistent: false, lockoutOnFailure: true);

        if (result.IsLockedOut)
        {
            log.LogWarning("Admin {UserName} is locked out", user.UserName);
            return StatusCode(StatusCodes.Status423Locked,
                Problem("Too many failed attempts. This account is locked for 15 minutes."));
        }
        if (result.RequiresTwoFactor) return Ok(new { status = "twoFactor" });
        if (result.Succeeded)
        {
            // Password OK but 2FA isn't set up yet. The session works only for the setup endpoints;
            // the admin API stays closed until 2FA is done (the Admin policy requires amr=mfa).
            log.LogInformation("Admin {UserName} signed in with password; 2FA setup required", user.UserName);
            return Ok(new { status = "setup" });
        }

        log.LogWarning("Admin login failed for {UserName}", user.UserName);
        return Unauthorized(Problem(InvalidLogin));
    }

    [HttpPost("admin/2fa")]
    [EnableRateLimiting(AuthSetup.LoginRateLimit)]
    public async Task<IActionResult> AdminTwoFactor(TwoFactorRequest request)
    {
        var user = await signIn.GetTwoFactorAuthenticationUserAsync();
        if (user is null) return Unauthorized(Problem("Your login expired. Enter your username and password again."));

        Microsoft.AspNetCore.Identity.SignInResult result;
        if (!string.IsNullOrWhiteSpace(request.RecoveryCode))
            result = await signIn.TwoFactorRecoveryCodeSignInAsync(request.RecoveryCode.Replace(" ", "").Trim());
        else
            result = await signIn.TwoFactorAuthenticatorSignInAsync(
                (request.Code ?? "").Replace(" ", "").Trim(), isPersistent: false, rememberClient: false);

        if (result.IsLockedOut)
        {
            log.LogWarning("Admin {UserName} is locked out (2FA)", user.UserName);
            return StatusCode(StatusCodes.Status423Locked,
                Problem("Too many failed attempts. This account is locked for 15 minutes."));
        }
        if (!result.Succeeded)
        {
            log.LogWarning("Admin {UserName} entered a wrong 2FA code", user.UserName);
            return Unauthorized(Problem("That code isn't right. Try the newest code from your app."));
        }

        log.LogInformation("Admin {UserName} signed in with 2FA", user.UserName);
        return Ok(new { status = "signedIn" });
    }

    /// <summary>First-time 2FA setup: the key to add to the authenticator app.</summary>
    [HttpGet("admin/2fa/setup")]
    [Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> GetTwoFactorSetup()
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Unauthorized();
        if (user.TwoFactorEnabled) return Conflict(Problem("Two-step verification is already set up."));

        var key = await users.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
        {
            await users.ResetAuthenticatorKeyAsync(user);
            key = await users.GetAuthenticatorKeyAsync(user);
        }

        var label = Uri.EscapeDataString($"{Issuer}:{user.UserName}");
        var uri = $"otpauth://totp/{label}?secret={key}&issuer={Uri.EscapeDataString(Issuer)}&digits=6";
        return Ok(new { key = FormatKey(key!), uri });
    }

    /// <summary>Confirms the first code from the app, turns 2FA on and returns recovery codes (shown once).</summary>
    [HttpPost("admin/2fa/setup")]
    [Authorize(Roles = Roles.Admin)]
    [EnableRateLimiting(AuthSetup.LoginRateLimit)]
    public async Task<IActionResult> ConfirmTwoFactorSetup(SetupConfirmRequest request)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Unauthorized();
        if (user.TwoFactorEnabled) return Conflict(Problem("Two-step verification is already set up."));

        var valid = await users.VerifyTwoFactorTokenAsync(
            user, users.Options.Tokens.AuthenticatorTokenProvider, request.Code.Replace(" ", "").Trim());
        if (!valid)
        {
            await users.AccessFailedAsync(user); // counts toward the lockout
            return Unauthorized(Problem("That code isn't right. Try the newest code from your app."));
        }

        await users.SetTwoFactorEnabledAsync(user, true);
        var recoveryCodes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10);

        // Sign in again, now marked as a 2FA sign-in, so the admin API opens.
        await signIn.SignOutAsync();
        await signIn.SignInWithClaimsAsync(user, isPersistent: false, [new Claim("amr", "mfa")]);

        log.LogInformation("Admin {UserName} set up 2FA", user.UserName);
        return Ok(new { recoveryCodes });
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await signIn.SignOutAsync();
        return NoContent();
    }

    private ProblemDetails Problem(string message) => new() { Title = message };

    /// <summary>"ABCDEFGH..." → "abcd efgh ..." (easier to type into the app by hand).</summary>
    private static string FormatKey(string key) =>
        string.Join(' ', Enumerable.Range(0, (key.Length + 3) / 4)
            .Select(i => key.Substring(i * 4, Math.Min(4, key.Length - i * 4)))).ToLowerInvariant();
}
