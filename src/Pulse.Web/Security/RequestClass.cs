namespace Pulse.Web.Security;

// What a request costs us if it is repeated without limit. The classes differ in what an attacker
// gets out of repetition, not in how expensive they are to serve.
public enum RequestClass
{
    // Guessing has value here and nowhere else.
    Auth,

    // Each request makes us open a connection to a host of the caller's choosing, from our address.
    // That is the only class where repetition is aimed at somebody else.
    Probe,

    Write,
    Read,
    Public,

    // Stylesheets and scripts. One page view fetches several, so they get a budget of their own -
    // generous, but a budget. They had none at all, and the test for one was "the path contains a
    // dot", so any URL ending in a dot escaped every limit in the product.
    Asset,
}

// Classification by request shape rather than by attribute. An attribute has to be remembered on
// every new endpoint, and the one that is forgotten is unlimited - the same fail-open shape the
// tenant filter deliberately avoids.
public static class RequestClassifier
{
    private static readonly string[] _authSurfaces =
    [
        "/identity/account/login",
        "/identity/account/register",
        "/identity/account/forgotpassword",
        "/identity/account/resetpassword",
    ];

    // Where static files actually live. Anything outside these is a route, whatever it is named:
    // /demo/slow/anything.css is a controller action that holds a request for two and a half seconds,
    // and calling it an asset handed an attacker an unlimited supply of them.
    private static readonly string[] _assetRoots =
    [
        "/css/",
        "/js/",
        "/lib/",
    ];

    private static readonly string[] _assetFiles =
    [
        "/favicon.ico",
        "/favicon.svg",
        "/robots.txt",
    ];

    public static RequestClass For(string method, string path, bool authenticated)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(path);

        var isPost = string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase);
        var isRead = string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase)
            || string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase);

        if (IsAsset(path))
        {
            return RequestClass.Asset;
        }

        // Only the submission. Rendering a sign-in form is a page view, and counting it would lock a
        // person out of the screen where they explain themselves.
        if (isPost && IsAuthSurface(path))
        {
            return RequestClass.Auth;
        }

        if (isPost && IsRunNow(path))
        {
            return RequestClass.Probe;
        }

        if (!authenticated)
        {
            return RequestClass.Public;
        }

        return isRead ? RequestClass.Read : RequestClass.Write;
    }

    private static bool IsAuthSurface(string path) =>
        Array.Exists(_authSurfaces, surface => path.StartsWith(surface, StringComparison.OrdinalIgnoreCase));

    private static bool IsRunNow(string path) =>
        path.StartsWith("/checks/", StringComparison.OrdinalIgnoreCase)
        && path.EndsWith("/run", StringComparison.OrdinalIgnoreCase);

    private static bool IsAsset(string path) =>
        Array.Exists(_assetRoots, root => path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        || Array.Exists(_assetFiles, file => path.Equals(file, StringComparison.OrdinalIgnoreCase));
}
