namespace Pulse.Web.Security;

// AddDefaultIdentity brings in the whole framework Identity UI as a Razor class library. Most of it
// was never read, never styled and never wanted here - and one of those pages,
// /Identity/Account/RegisterConfirmation, answers 200 for an address that has an account and 404 for
// one that does not. That is anonymous account enumeration, and it hands out precisely the fact that
// Login and ForgotPassword go out of their way to withhold.
//
// So the Identity surface is an allow-list rather than whatever the package happens to ship. The
// pages below are the ones this product has deliberately written or deliberately uses; everything
// else under /Identity is not found.
public static class IdentitySurface
{
    private static readonly string[] _ours =
    [
        "/identity/account/login",
        "/identity/account/logout",
        "/identity/account/register",
        "/identity/account/forgotpassword",
        "/identity/account/forgotpasswordconfirmation",
        "/identity/account/resetpassword",
        "/identity/account/resetpasswordconfirmation",
        "/identity/account/accessdenied",
    ];

    public static bool IsOurs(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return Array.Exists(_ours, ours => path.Equals(ours, StringComparison.OrdinalIgnoreCase));
    }

    public static IApplicationBuilder UseIdentitySurface(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.Use(async (context, next) =>
        {
            var path = context.Request.Path.Value ?? string.Empty;

            // Not a redirect and not a refusal - simply not there. A 403 would confirm the page
            // exists, which is the same mistake in a politer sentence.
            if (path.StartsWith("/identity/", StringComparison.OrdinalIgnoreCase) && !IsOurs(path))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;

                return;
            }

            await next(context);
        });
    }
}
