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
        var action = ActionOf(html, fields.Keys, actionContains);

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
            ["RetryDelaySeconds"] = "30",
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
    private static string ActionOf(string html, IEnumerable<string> fieldNames, string? actionContains)
    {
        // A button-only form carries no field to recognise it by, so those name the action instead.
        var probe = actionContains is null ? $"name=\"{fieldNames.First()}\"" : null;

        foreach (Match form in FormElement().Matches(html))
        {
            var action = form.Groups[1].Value;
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

    [GeneratedRegex(@"name=""__RequestVerificationToken""[^>]*value=""([^""]+)""")]
    private static partial Regex AntiforgeryField();

    [GeneratedRegex(@"<form[^>]*action=""([^""]+)""[^>]*>(.*?)</form>", RegexOptions.Singleline)]
    private static partial Regex FormElement();
}
