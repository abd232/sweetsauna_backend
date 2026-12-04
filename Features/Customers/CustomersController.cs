using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using backend.Data;
using backend.Data.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace backend.Features.Customers;

/// <summary>
/// Shopper sign-in with phone number + SMS code (no password).
///
///   POST /api/customer/start     {phoneNumber}        → { next: "done" }  already signed in with this number here
///                                                    → { next: "code", resendAfterSeconds } SMS sent
///   POST /api/customer/verify    {phoneNumber, code}  → { next: "done" }    known customer, signed in
///                                                    → { next: "details" } new number: ask name + address
///   POST /api/customer/register  {name, address}      → signed in (new customers, after verify)
///   GET  /api/customer/me                             → { isSignedIn, name, phoneNumber, address }
///   PUT  /api/customer/me        {name, address}
///   POST /api/customer/logout                         → forgets this device
///
/// Messages are in Arabic (they're shown to shoppers).
/// </summary>
[ApiController]
[Route("api/customer")]
public class CustomersController(
    AppDbContext db,
    ISmsSender sms,
    VerifiedPhoneCookie verifiedPhone,
    ILogger<CustomersController> log) : ControllerBase
{
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ResendWait = TimeSpan.FromSeconds(60);
    private const int MaxCodesPerNumberPerHour = 3;
    private const int MaxCodesPerIpPerHour = 10;
    private const int MaxAttempts = 5;

    private const string InvalidPhone = "أدخل رقم جوال صحيحاً يبدأ بـ 05 ويتكون من 10 أرقام.";
    private const string BlockedPhone = "لا يمكن استخدام هذا الرقم. تواصل مع المتجر للمساعدة.";

    public sealed record StartRequest(string? PhoneNumber);
    public sealed record VerifyRequest(string? PhoneNumber, string? Code);

    public sealed class DetailsRequest
    {
        [Required(ErrorMessage = "الاسم مطلوب.")]
        [MaxLength(100, ErrorMessage = "الاسم طويل جداً (100 حرف كحد أقصى).")]
        public string Name { get; set; } = "";

        [Required(ErrorMessage = "العنوان مطلوب.")]
        [MaxLength(300, ErrorMessage = "العنوان طويل جداً (300 حرف كحد أقصى).")]
        public string Address { get; set; } = "";
    }

    [HttpGet("me")]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        var current = await CustomerAuth.CurrentAsync(HttpContext);
        if (current is null) return Ok(new { isSignedIn = false });

        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == current.Value.CustomerId, ct);
        return customer is null ? Ok(new { isSignedIn = false }) : Ok(ToMe(customer));
    }

    /// <summary>Step 1: phone number → send an SMS code (or "done" if this device is already signed in with it).</summary>
    [HttpPost("start")]
    [EnableRateLimiting(CustomerAuth.SmsRateLimit)]
    public async Task<IActionResult> Start(StartRequest request, CancellationToken ct)
    {
        var phone = PhoneNumbers.Normalize(request.PhoneNumber);
        if (phone is null) return FieldError("phoneNumber", InvalidPhone);
        if (await IsBlocked(phone, ct)) return FieldError("phoneNumber", BlockedPhone, StatusCodes.Status403Forbidden);

        // Already signed in on this device with this number? Nothing to do.
        var current = await CustomerAuth.CurrentAsync(HttpContext);
        if (current is not null
            && await db.Customers.AnyAsync(c => c.Id == current.Value.CustomerId && c.PhoneNumber == phone, ct))
            return Ok(new { next = "done" });

        // Limits (each SMS costs money).
        var now = DateTime.UtcNow;
        var hourAgo = now.AddHours(-1);
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();

        var lastSent = await db.PhoneVerifications.Where(v => v.PhoneNumber == phone)
            .OrderByDescending(v => v.CreatedAt).Select(v => (DateTime?)v.CreatedAt).FirstOrDefaultAsync(ct);
        if (lastSent is { } last && now - last < ResendWait)
        {
            var wait = (int)Math.Ceiling((ResendWait - (now - last)).TotalSeconds);
            return TooMany($"انتظر {wait} ثانية قبل طلب رمز جديد.", wait);
        }
        if (await db.PhoneVerifications.CountAsync(v => v.PhoneNumber == phone && v.CreatedAt > hourAgo, ct) >= MaxCodesPerNumberPerHour
            || (ip is not null && await db.PhoneVerifications.CountAsync(v => v.IpAddress == ip && v.CreatedAt > hourAgo, ct) >= MaxCodesPerIpPerHour))
        {
            return TooMany("طلبت رموزاً كثيرة. حاول مرة أخرى بعد ساعة.", 3600);
        }

        // Create and send the code. Only a salted hash is stored.
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var verification = new PhoneVerification
        {
            PhoneNumber = phone,
            Salt = salt,
            CodeHash = Hash(salt, code),
            IpAddress = ip,
            CreatedAt = now,
            ExpiresAt = now + CodeLifetime,
        };
        db.PhoneVerifications.Add(verification);
        await db.SaveChangesAsync(ct);

        var error = await sms.SendAsync(PhoneNumbers.ToInternational(phone), $"رمز التحقق في Sweet Sauna: {code}", ct);
        if (error is not null)
        {
            db.PhoneVerifications.Remove(verification); // don't count a failed send against the limits
            await db.SaveChangesAsync(ct);
            return StatusCode(StatusCodes.Status502BadGateway,
                new ProblemDetails { Title = "تعذر إرسال الرسالة. حاول مرة أخرى بعد قليل." });
        }

        return Ok(new { next = "code", resendAfterSeconds = (int)ResendWait.TotalSeconds });
    }

    /// <summary>Step 2: check the SMS code.</summary>
    [HttpPost("verify")]
    [EnableRateLimiting(CustomerAuth.SmsRateLimit)]
    public async Task<IActionResult> Verify(VerifyRequest request, CancellationToken ct)
    {
        var phone = PhoneNumbers.Normalize(request.PhoneNumber);
        if (phone is null) return FieldError("phoneNumber", InvalidPhone);
        if (await IsBlocked(phone, ct)) return FieldError("phoneNumber", BlockedPhone, StatusCodes.Status403Forbidden);

        var now = DateTime.UtcNow;
        var verification = await db.PhoneVerifications
            .Where(v => v.PhoneNumber == phone && v.UsedAt == null)
            .OrderByDescending(v => v.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (verification is null || verification.ExpiresAt < now)
            return FieldError("code", "انتهت صلاحية الرمز. اطلب رمزاً جديداً.");
        if (verification.Attempts >= MaxAttempts)
            return FieldError("code", "محاولات كثيرة خاطئة. اطلب رمزاً جديداً.");

        var code = new string((request.Code ?? "").Where(char.IsDigit).ToArray());
        var matches = CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(Hash(verification.Salt, code)), Encoding.ASCII.GetBytes(verification.CodeHash));

        if (!matches)
        {
            verification.Attempts++;
            await db.SaveChangesAsync(ct);
            var left = MaxAttempts - verification.Attempts;
            return FieldError("code", left > 0 ? $"الرمز غير صحيح. تبقى {left} محاولات." : "محاولات كثيرة خاطئة. اطلب رمزاً جديداً.");
        }

        verification.UsedAt = now;

        var customer = await db.Customers.FirstOrDefaultAsync(c => c.PhoneNumber == phone, ct);
        if (customer is null)
        {
            // New number: proven, now ask for name + address.
            await db.SaveChangesAsync(ct);
            verifiedPhone.Set(Response, phone);
            return Ok(new { next = "details" });
        }

        customer.IsVerified = true;
        await SignInOnThisDevice(customer, ct);
        log.LogInformation("Customer {CustomerId} signed in on a new device", customer.Id);
        return Ok(new { next = "done", me = ToMe(customer) });
    }

    /// <summary>Step 3 (new customers only): name + address → account created and signed in.</summary>
    [HttpPost("register")]
    [EnableRateLimiting(CustomerAuth.SmsRateLimit)]
    public async Task<IActionResult> Register(DetailsRequest request, CancellationToken ct)
    {
        var phone = verifiedPhone.Get(Request);
        if (phone is null)
            return BadRequest(new ProblemDetails { Title = "انتهت الجلسة. أدخل رقم الجوال من جديد.", Extensions = { ["code"] = "restart" } });
        if (await IsBlocked(phone, ct)) return FieldError("phoneNumber", BlockedPhone, StatusCodes.Status403Forbidden);

        // Normally new; if the number registered meanwhile (another tab), just sign in to it.
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.PhoneNumber == phone, ct);
        if (customer is null)
        {
            customer = new Customer
            {
                PhoneNumber = phone,
                Name = request.Name.Trim(),
                Address = request.Address.Trim(),
                IsVerified = true,
            };
            db.Customers.Add(customer);
            await db.SaveChangesAsync(ct);
            log.LogInformation("New customer {CustomerId} registered", customer.Id);
        }

        await SignInOnThisDevice(customer, ct);
        verifiedPhone.Clear(Response);
        return Ok(new { next = "done", me = ToMe(customer) });
    }

    [HttpPut("me")]
    [Authorize(Policy = CustomerAuth.Policy)]
    public async Task<IActionResult> UpdateMe(DetailsRequest request, CancellationToken ct)
    {
        var ids = CustomerAuth.Ids(User)!.Value;
        var customer = await db.Customers.FirstAsync(c => c.Id == ids.CustomerId, ct);
        customer.Name = request.Name.Trim();
        customer.Address = request.Address.Trim();
        await db.SaveChangesAsync(ct);
        return Ok(ToMe(customer));
    }

    /// <summary>Signs this device out (the device row is revoked, so the cookie can't be reused).</summary>
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var current = await CustomerAuth.CurrentAsync(HttpContext);
        if (current is not null)
        {
            await db.CustomerDevices.Where(d => d.Id == current.Value.DeviceId)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.RevokedAt, DateTime.UtcNow), ct);
        }
        await HttpContext.SignOutAsync(CustomerAuth.Scheme);
        return NoContent();
    }

    // ---------- helpers ----------

    private async Task SignInOnThisDevice(Customer customer, CancellationToken ct)
    {
        // Signing in as someone new on this browser: retire the old device first.
        var previous = await CustomerAuth.CurrentAsync(HttpContext);
        if (previous is not null)
        {
            await db.CustomerDevices.Where(d => d.Id == previous.Value.DeviceId)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.RevokedAt, DateTime.UtcNow), ct);
        }

        var userAgent = Request.Headers.UserAgent.ToString();
        var device = new CustomerDevice
        {
            Customer = customer,
            UserAgent = userAgent.Length > 300 ? userAgent[..300] : userAgent,
            CreatedAt = DateTime.UtcNow,
            LastSeenAt = DateTime.UtcNow,
        };
        db.CustomerDevices.Add(device);
        await db.SaveChangesAsync(ct);
        await CustomerAuth.SignInAsync(HttpContext, customer.Id, device.Id);
    }

    private Task<bool> IsBlocked(string phone, CancellationToken ct) =>
        db.BlockedPhoneNumbers.AnyAsync(b => b.PhoneNumber == phone, ct);

    private static string Hash(string salt, string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{salt}:{code}")));

    private static object ToMe(Customer c) =>
        new { isSignedIn = true, name = c.Name, phoneNumber = c.PhoneNumber, address = c.Address };

    private ObjectResult FieldError(string field, string message, int status = StatusCodes.Status400BadRequest)
    {
        var problem = new ValidationProblemDetails(new Dictionary<string, string[]> { [field] = [message] })
        {
            Title = message,
            Status = status,
        };
        return StatusCode(status, problem);
    }

    private ObjectResult TooMany(string message, int retryAfterSeconds)
    {
        Response.Headers.RetryAfter = retryAfterSeconds.ToString();
        return StatusCode(StatusCodes.Status429TooManyRequests,
            new ProblemDetails { Title = message, Status = 429, Extensions = { ["retryAfterSeconds"] = retryAfterSeconds } });
    }
}
