using System.Globalization;
using System.Text.RegularExpressions;

namespace Pulse.Web.Tests;

// Drives the application the way a browser does: cookies are carried by the handler, and every
// form post first reads the page to lift its antiforgery token.
internal sealed partial class PulseBrowser(HttpClient client) : IDisposable
{
    private const string _password = "Str0ng!Passw0rd";

    public Task<string> GetAsync(string path) => client.GetStringAsync(new Uri(path, UriKind.Relative));

    public Task<HttpResponseMessage> GetResponseAsync(string path) =>
        client.GetAsync(new Uri(path, UriKind.Relative));

    // The post goes to the action the form itself declares. Deriving it any other way lets a form
    // point somewhere that rejects the post while the test stays green.
    public async Task<HttpResponseMessage> SubmitAsync(
        string formPath,
        Dictionary<string, string> fields,
        string? actionContains = null)
    {
        var html = await GetAsync(formPath);
        var action = ActionOf(html, fields.Keys, actionContains, formPath);

        fields["__RequestVerificationToken"] = Token(html);

        using var body = new FormUrlEncodedContent(fields);

        return await client.PostAsync(new Uri(action, UriKind.Relative), body);
    }

    public Task<HttpResponseMessage> RegisterAsync(string organisation, string email) =>
        SubmitAsync("/Identity/Account/Register", new Dictionary<string, string>
        {
            ["Input.Organisation"] = organisation,
            ["Input.Email"] = email,
            ["Input.Password"] = _password,
            ["Input.ConfirmPassword"] = _password,
        });

    // A real cross-tenant attempt carries a valid session and a valid token, both lifted from a page
    // this account is genuinely allowed to see, and points them at somebody else's resource.
    public async Task<HttpResponseMessage> PostWithTokenBorrowedFromAsync(
        string tokenPath,
        string targetPath,
        Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = Token(await GetAsync(tokenPath));

        using var body = new FormUrlEncodedContent(fields);

        return await client.PostAsync(new Uri(targetPath, UriKind.Relative), body);
    }

    public Task<HttpResponseMessage> SignInAsync(string email, string password) =>
        SubmitAsync("/Identity/Account/Login", new Dictionary<string, string>
        {
            ["Input.Email"] = email,
            ["Input.Password"] = password,
            ["Input.RememberMe"] = "false",
        });

    public Task<HttpResponseMessage> RequestPasswordResetAsync(string email) =>
        SubmitAsync("/Identity/Account/ForgotPassword", new Dictionary<string, string>
        {
            ["Input.Email"] = email,
        });

    public Task<HttpResponseMessage> ResetPasswordAsync(string resetPath, string email, string password) =>
        SubmitAsync(resetPath, new Dictionary<string, string>
        {
            ["Input.Email"] = email,
            ["Input.Password"] = password,
            ["Input.ConfirmPassword"] = password,
            ["Input.Code"] = CodeIn(resetPath),
        });

    // The token rides in the query string of the link from the email, which is where the page reads it.
    private static string CodeIn(string path)
    {
        var match = ResetCode().Match(path);

        Assert.True(match.Success, $"The reset link {path} carries no code.");

        return Uri.UnescapeDataString(match.Groups[1].Value);
    }

    public Task<HttpResponseMessage> AddSiteAsync(string name) =>
        SubmitAsync("/sites/create", new Dictionary<string, string> { ["Name"] = name });

    public Task<HttpResponseMessage> AddHttpCheckAsync(Guid siteId, string url, int intervalSeconds)
    {
        var path = FormattableString.Invariant($"/sites/{siteId}/checks/create");

        return SubmitAsync(path, new Dictionary<string, string>
        {
            ["Kind"] = "Http",
            ["Url"] = url,
            ["IntervalSeconds"] = intervalSeconds.ToString(CultureInfo.InvariantCulture),
            ["TimeoutMs"] = "5000",
            ["FailureThreshold"] = "2",
        });
    }

    public void Dispose() => client.Dispose();

    private static string Token(string html)
    {
        var match = AntiforgeryField().Match(html);

        Assert.True(match.Success, "The page carries no antiforgery token, so it cannot be submitted.");

        return match.Groups[1].Value;
    }

    // The page carries a logout form in the navigation, so the right form is the one that actually
    // contains a field this submission is filling in.
    private static string ActionOf(string html, IEnumerable<string> fieldNames, string? actionContains, string formPath)
    {
        // A button-only form carries no field to recognise it by, so those name the action instead.
        var probe = actionContains is null ? $"name=\"{fieldNames.First()}\"" : null;

        foreach (Match form in FormElement().Matches(html))
        {
            // A form with no action posts to the page it was served from, which is what a browser does
            // and what most of these pages rely on. Requiring the attribute would only test the subset
            // that happens to spell it out.
            var declared = ActionAttribute().Match(form.Groups[1].Value);
            var action = declared.Success ? declared.Groups[1].Value : formPath;
            var matches = probe is null
                ? action.Contains(actionContains!, StringComparison.Ordinal)
                : form.Value.Contains(probe, StringComparison.Ordinal);

            if (matches)
            {
                return action;
            }
        }

        Assert.Fail($"No form on the page matches {probe ?? actionContains}.");

        return string.Empty;
    }

    [GeneratedRegex(@"[?&]code=([^&\s]+)")]
    private static partial Regex ResetCode();

    [GeneratedRegex(@"name=""__RequestVerificationToken""[^>]*value=""([^""]+)""")]
    private static partial Regex AntiforgeryField();

    [GeneratedRegex(@"<form([^>]*)>(.*?)</form>", RegexOptions.Singleline)]
    private static partial Regex FormElement();

    [GeneratedRegex(@"action=""([^""]*)""")]
    private static partial Regex ActionAttribute();
}
