using System.Collections.Concurrent;
using System.Security.Claims;

namespace AfterQuake.Web.Middleware;

/// <summary>
/// Sliding-window limit for public form posts. Each form has its own counter: failed logins
/// must never use up the quota for reporting an emergency from the same IP.
/// </summary>
public class RateLimitingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ConcurrentDictionary<string, SlidingWindowCounter> _counters = new();
    private readonly Timer _cleanupTimer;

    // Path -> (anonymous limit, authenticated limit) per minute.
    private static readonly Dictionary<string, (int Anonymous, int Authenticated)> _limits = new(StringComparer.OrdinalIgnoreCase)
    {
        ["/Emergency/Report"] = (20, 30),
        ["/Home/Sos"] = (20, 30),
        ["/HelpRequest/Create"] = (10, 30),
        ["/Person/ReportMissing"] = (5, 30),
        ["/Person/ReportFound"] = (5, 30),
        ["/Person/AmSafe"] = (5, 30),
        ["/Donation/Create"] = (5, 30),
        ["/Account/Login"] = (5, 30),
        ["/Account/LoginWith2fa"] = (5, 30),
        ["/Account/Register"] = (5, 30),
        ["/Account/ForgotPassword"] = (5, 30),
        ["/Account/ResendConfirmation"] = (5, 30),
        ["/api/auth/register"] = (5, 30)
    };

    private static readonly TimeSpan _window = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan _cleanupInterval = TimeSpan.FromMinutes(5);

    public RateLimitingMiddleware(RequestDelegate next)
    {
        _next = next;
        _cleanupTimer = new Timer(CleanupStaleEntries, null, _cleanupInterval, _cleanupInterval);
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = (context.Request.Path.Value ?? "").TrimEnd('/');
        if (HttpMethods.IsPost(context.Request.Method) && _limits.TryGetValue(path, out var limits))
        {
            var authenticated = context.User.Identity?.IsAuthenticated == true;
            var limit = authenticated ? limits.Authenticated : limits.Anonymous;
            var key = $"{path.ToLowerInvariant()}|{GetClientKey(context)}";
            var counter = _counters.GetOrAdd(key, _ => new SlidingWindowCounter(_window));

            if (!counter.TryIncrement(limit, out var retryAfter, out var remaining))
            {
                context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                context.Response.Headers.RetryAfter = Math.Max(1, Math.Ceiling(retryAfter.TotalSeconds)).ToString("0");
                context.Response.Headers["X-RateLimit-Reset"] = DateTimeOffset.UtcNow.Add(retryAfter).ToUnixTimeSeconds().ToString();
                await context.Response.WriteAsJsonAsync(new { error = "Demasiadas solicitudes. Intente nuevamente en un minuto. Si es una emergencia, llama al 911." });
                return;
            }

            context.Response.Headers["X-RateLimit-Remaining"] = remaining.ToString();
        }

        await _next(context);
    }

    private void CleanupStaleEntries(object? state)
    {
        var cutoff = DateTime.UtcNow - _window;
        foreach (var kvp in _counters)
        {
            if (kvp.Value.LastActivity < cutoff)
                _counters.TryRemove(kvp.Key, out _);
        }
    }

    private static string GetClientKey(HttpContext context)
    {
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId != null)
            return $"user:{userId}";
        return $"ip:{context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
    }

    private sealed class SlidingWindowCounter
    {
        private readonly object _lock = new();
        private readonly Queue<DateTime> _timestamps = new();
        private readonly TimeSpan _window;
        private DateTime _lastActivity = DateTime.UtcNow;

        public SlidingWindowCounter(TimeSpan window) => _window = window;

        public DateTime LastActivity { get { lock (_lock) return _lastActivity; } }

        public bool TryIncrement(int limit, out TimeSpan retryAfter, out int remaining)
        {
            lock (_lock)
            {
                var now = DateTime.UtcNow;
                while (_timestamps.Count > 0 && _timestamps.Peek() < now - _window)
                    _timestamps.Dequeue();
                _lastActivity = now;
                if (_timestamps.Count >= limit)
                {
                    retryAfter = _timestamps.Peek() + _window - now;
                    remaining = 0;
                    return false;
                }
                _timestamps.Enqueue(now);
                retryAfter = TimeSpan.Zero;
                remaining = limit - _timestamps.Count;
                return true;
            }
        }
    }
}

public static class RateLimitingMiddlewareExtensions
{
    public static IApplicationBuilder UseRateLimiting(this IApplicationBuilder builder)
    {
        return builder.UseMiddleware<RateLimitingMiddleware>();
    }
}
