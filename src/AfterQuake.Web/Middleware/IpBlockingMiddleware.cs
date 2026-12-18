using System.Collections.Concurrent;

namespace AfterQuake.Web.Middleware;

/// <summary>
/// Blocks an IP after repeated failed logins, but only on the login endpoints. Blocking the
/// whole site would also stop everybody sharing that IP (a shelter's Wi-Fi, a carrier NAT)
/// from reporting emergencies.
/// </summary>
public class IpBlockingMiddleware
{
    private readonly RequestDelegate _next;
    private static readonly ConcurrentDictionary<string, FailedAttempts> _attempts = new();
    private static readonly Timer _cleanupTimer = new(_ => Cleanup(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));

    internal const int MaxAttempts = 10;
    internal static readonly TimeSpan BlockDuration = TimeSpan.FromMinutes(15);
    internal static readonly TimeSpan AttemptWindow = TimeSpan.FromMinutes(5);

    private static readonly string[] _protectedPaths = { "/Account/Login", "/Account/LoginWith2fa", "/api/auth/login" };

    public IpBlockingMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        context.Items["ClientIp"] = ip;

        if (HttpMethods.IsPost(context.Request.Method) &&
            _protectedPaths.Any(p => context.Request.Path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase)) &&
            IsBlocked(ip, out var retryAfter))
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
            await context.Response.WriteAsJsonAsync(new { error = "Demasiados intentos fallidos. Intenta en 15 minutos." });
            return;
        }

        await _next(context);
    }

    public static bool IsBlocked(string ip, out TimeSpan retryAfter)
    {
        retryAfter = TimeSpan.Zero;
        if (!_attempts.TryGetValue(ip, out var entry)) return false;
        lock (entry)
        {
            if (entry.BlockedUntil is not { } until) return false;
            if (until <= DateTime.UtcNow)
            {
                entry.BlockedUntil = null;
                entry.Count = 0;
                return false;
            }
            retryAfter = until - DateTime.UtcNow;
            return true;
        }
    }

    public static void RecordFailure(string ip)
    {
        var entry = _attempts.GetOrAdd(ip, _ => new FailedAttempts());
        lock (entry)
        {
            var now = DateTime.UtcNow;
            if (now - entry.WindowStart > AttemptWindow)
            {
                entry.WindowStart = now;
                entry.Count = 0;
            }
            entry.Count++;
            entry.LastAttempt = now;
            if (entry.Count >= MaxAttempts)
                entry.BlockedUntil = now + BlockDuration;
        }
    }

    public static void RecordSuccess(string ip) => _attempts.TryRemove(ip, out _);

    private static void Cleanup()
    {
        var now = DateTime.UtcNow;
        foreach (var (ip, entry) in _attempts)
        {
            lock (entry)
            {
                var blocked = entry.BlockedUntil is { } until && until > now;
                if (!blocked && now - entry.LastAttempt > AttemptWindow)
                    _attempts.TryRemove(ip, out _);
            }
        }
    }

    private sealed class FailedAttempts
    {
        public int Count { get; set; }
        public DateTime WindowStart { get; set; } = DateTime.UtcNow;
        public DateTime LastAttempt { get; set; } = DateTime.UtcNow;
        public DateTime? BlockedUntil { get; set; }
    }
}

public static class IpBlockingMiddlewareExtensions
{
    public static IApplicationBuilder UseIpBlocking(this IApplicationBuilder builder) =>
        builder.UseMiddleware<IpBlockingMiddleware>();
}
