namespace Pulse.Web.Security;

// SPEC-01 D-14, verbatim. Set on every response including errors and static files, because the one
// that is missed is the one that matters.
public static class SecurityHeaders
{
    // No 'unsafe-inline' anywhere. That is only possible because the product ships no inline script
    // and no external asset, and a gate in verify.ps1 fails if an inline <script> ever reappears -
    // otherwise the policy would be quietly weakened to accommodate it.
    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; " +
        "font-src 'self'; connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.Use(async (context, next) =>
        {
            var headers = context.Response.Headers;

            headers["Content-Security-Policy"] = ContentSecurityPolicy;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            headers["X-Frame-Options"] = "DENY";
            headers["Permissions-Policy"] = "geolocation=(), microphone=(), camera=(), payment=()";

            await next(context);
        });
    }
}
