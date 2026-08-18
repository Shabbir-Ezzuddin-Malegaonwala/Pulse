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

    public async Task<HttpResponseMessage> SubmitAsync(
        string formPath,
        string postPath,
        Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = Token(await GetAsync(formPath));

        using var body = new FormUrlEncodedContent(fields);

        return await client.PostAsync(new Uri(postPath, UriKind.Relative), body);
    }

    public Task<HttpResponseMessage> RegisterAsync(string organisation, string email) =>
        SubmitAsync("/Identity/Account/Register", "/Identity/Account/Register", new Dictionary<string, string>
        {
            ["Input.Organisation"] = organisation,
            ["Input.Email"] = email,
            ["Input.Password"] = _password,
            ["Input.ConfirmPassword"] = _password,
        });

    public Task<HttpResponseMessage> AddSiteAsync(string name) =>
        SubmitAsync("/sites/create", "/sites", new Dictionary<string, string> { ["Name"] = name });

    public Task<HttpResponseMessage> AddHttpCheckAsync(Guid siteId, string url, int intervalSeconds)
    {
        var path = FormattableString.Invariant($"/sites/{siteId}/checks");

        return SubmitAsync(path + "/create", path, new Dictionary<string, string>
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

    [GeneratedRegex(@"name=""__RequestVerificationToken""[^>]*value=""([^""]+)""")]
    private static partial Regex AntiforgeryField();
}
