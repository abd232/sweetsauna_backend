using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace backend.Features.Auth;

/// <summary>
/// CSRF protection for the API: every POST / PUT / PATCH / DELETE must send the anti-forgery token
/// (X-XSRF-TOKEN header, value from the XSRF-TOKEN cookie set by GET /api/auth/csrf).
/// A request from another website can't read that cookie, so it can't send the header.
/// Missing or wrong token → 400.
/// </summary>
public sealed class CsrfValidationFilter(IAntiforgery antiforgery) : IAsyncAuthorizationFilter
{
    private static readonly string[] SafeMethods = ["GET", "HEAD", "OPTIONS", "TRACE"];

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (SafeMethods.Contains(context.HttpContext.Request.Method, StringComparer.OrdinalIgnoreCase)) return;

        try
        {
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
