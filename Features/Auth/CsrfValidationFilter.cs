using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace backend.Features.Auth;

/// <summary>
/// CSRF protection for the API: every POST / PUT / PATCH / DELETE must send the anti-forgery token
/// (X-XSRF-TOKEN header, value from the XSRF-TOKEN cookie set by GET /api/auth/csrf).
/// A request from another website can't read that cookie, so it can't send the header.
/// Missing or wrong token → 400.
///
/// The token is NOT tied to who is signed in (see AnonymousScope): the site has two sign-ins
/// (admin cookie and customer cookie) and a token issued while anonymous must keep working after
/// a shopper signs in. The protection comes from the cookie + header pair, which other sites can't
/// read or send, together with the SameSite=Strict session cookies.
/// </summary>
public sealed class CsrfValidationFilter(IAntiforgery antiforgery) : IAsyncAuthorizationFilter
{
    private static readonly string[] SafeMethods = ["GET", "HEAD", "OPTIONS", "TRACE"];

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (SafeMethods.Contains(context.HttpContext.Request.Method, StringComparer.OrdinalIgnoreCase)) return;

        try
        {
            using (AnonymousScope.For(context.HttpContext))
                await antiforgery.ValidateRequestAsync(context.HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            context.Result = new BadRequestObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Security token missing or expired. Reload the page and try again.",
                Extensions = { ["code"] = "csrf" },
            });
        }
    }
}

/// <summary>
/// Temporarily presents the request as anonymous, so anti-forgery tokens are generated and
/// validated the same way whether or not (and as whom) the visitor is signed in.
/// </summary>
internal sealed class AnonymousScope : IDisposable
{
    private readonly HttpContext http;
    private readonly ClaimsPrincipal original;

    private AnonymousScope(HttpContext http)
    {
        this.http = http;
        original = http.User;
        http.User = new ClaimsPrincipal(new ClaimsIdentity());
    }

    public static AnonymousScope For(HttpContext http) => new(http);

    public void Dispose() => http.User = original;
}
