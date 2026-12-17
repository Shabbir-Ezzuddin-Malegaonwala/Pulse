using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;

namespace Pulse.Web.Security;

// SPEC-01 D-08. Fixed windows: enough at this scale, and explainable in one sentence.
public static class RateLimits
{
    public static readonly TimeSpan AuthWindow = TimeSpan.FromMinutes(15);

    private static readonly TimeSpan _minute = TimeSpan.FromMinutes(1);

    // Five attempts a quarter-hour is more than a person mistyping and useless to a machine.
    private const int _authPermits = 5;

    // Every one of these opens a connection to a host the caller names, so a loop turns us into a
    // request generator pointed at somebody else's site, sourced from our address. Ten a minute is
    // far more than the button is for.
    private const int _probePermits = 10;

    private const int _writePermits = 60;
    private const int _readPermits = 300;
    private const int _publicPermits = 120;

    // Generous, because one page view fetches several - and finite, because "no limiter" is not a
    // budget, it is the absence of one. Sixty page loads a minute from a single address is far more
    // than reading, and far less than an attack.
    private const int _assetPermits = 600;

    public static (int Permits, TimeSpan Window) For(RequestClass requestClass) => requestClass switch
    {
        RequestClass.Auth => (_authPermits, AuthWindow),
        RequestClass.Probe => (_probePermits, _minute),
        RequestClass.Write => (_writePermits, _minute),
        RequestClass.Read => (_readPermits, _minute),
        RequestClass.Public => (_publicPermits, _minute),
        RequestClass.Asset => (_assetPermits, _minute),
        _ => (0, _minute),
    };

    public static void AddPulseRateLimiting(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(Partition);

            options.OnRejected = (context, cancellationToken) =>
            {
                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;

                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        ((int)retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                }

                // Deliberately no body. The status-code middleware re-executes the branded page for
                // 429, so the refusal reads like the rest of the product rather than like a crash.
                return ValueTask.CompletedTask;
            };
        });

    private static RateLimitPartition<string> Partition(HttpContext context)
    {
        var authenticated = context.User.Identity?.IsAuthenticated == true;
        var requestClass = RequestClassifier.For(context.Request.Method, context.Request.Path, authenticated);

        var (permits, window) = For(requestClass);

        // Authenticated traffic is counted per account, so one busy customer cannot exhaust another
        // customer's allowance from behind the same office address. Everything else is counted per
        // address, which is all an anonymous caller gives us.
        var who = requestClass is RequestClass.Write or RequestClass.Read
            ? context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown"
            : context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        return RateLimitPartition.GetFixedWindowLimiter(
            FormattableString.Invariant($"{requestClass}|{who}"),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permits,
                Window = window,
                QueueLimit = 0,
            });
    }
}
