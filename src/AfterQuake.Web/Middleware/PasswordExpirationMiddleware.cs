using AfterQuake.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;

namespace AfterQuake.Web.Middleware;

/// <summary>
/// Sends users with an expired password to their profile, but only on pages that require
/// sign-in. Public pages stay reachable: an expired password must never stop someone from
/// reporting an emergency.
/// </summary>
public class PasswordExpirationMiddleware
{
    private readonly RequestDelegate _next;

    public PasswordExpirationMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated == true && RequiresCheck(context))
        {
            var userManager = context.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await userManager.GetUserAsync(context.User);
            if (user != null && await PasswordExpiration.IsExpiredAsync(userManager, user))
            {
                context.Response.Redirect("/Account/Profile?expired=true");
                return;
            }
        }
        await _next(context);
    }

    private static bool RequiresCheck(HttpContext context)
    {
        var path = context.Request.Path;
        if (path.StartsWithSegments("/api") || path.StartsWithSegments("/hubs") || path.StartsWithSegments("/Account"))
            return false;

        var endpoint = context.GetEndpoint();
        if (endpoint is null || endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            return false;
        return endpoint.Metadata.GetMetadata<IAuthorizeData>() is not null;
    }
}

public static class PasswordExpiration
{
    public const int MaxPasswordAgeDays = 90;
    private const string Provider = "PasswordExpiration";
    private const string TokenName = "LastChanged";

    public static async Task<bool> IsExpiredAsync(UserManager<ApplicationUser> userManager, ApplicationUser user)
    {
        var value = await userManager.GetAuthenticationTokenAsync(user, Provider, TokenName);
        if (string.IsNullOrEmpty(value))
            return true;
        if (!DateTime.TryParse(value, null, System.Globalization.DateTimeStyles.RoundtripKind, out var lastChange))
            return true;
        return (DateTime.UtcNow - lastChange.ToUniversalTime()).TotalDays > MaxPasswordAgeDays;
    }

    public static Task StampAsync(UserManager<ApplicationUser> userManager, ApplicationUser user) =>
        userManager.SetAuthenticationTokenAsync(user, Provider, TokenName, DateTime.UtcNow.ToString("O"));
}

public static class PasswordExpirationMiddlewareExtensions
{
    public static IApplicationBuilder UsePasswordExpiration(this IApplicationBuilder builder) =>
        builder.UseMiddleware<PasswordExpirationMiddleware>();
}
