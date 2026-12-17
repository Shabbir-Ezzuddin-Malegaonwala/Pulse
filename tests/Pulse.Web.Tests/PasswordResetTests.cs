using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Web.Notifications;

namespace Pulse.Web.Tests;

[Collection(nameof(PostgresCollectionDefinition))]
public sealed partial class PasswordResetTests(PostgresFixture fixture) : IDisposable
{
    private const string _newPassword = "An0ther!Passw0rd";

    private readonly RecordingEmailSender _mail = new();
    private readonly PulseApplication _application = new(fixture.ConnectionString);
    private int _accounts;

    [Fact]
    public async Task SomeoneWhoForgetsTheirPasswordCanSetANewOneAndSignInWithIt()
    {
        var email = Email();

        using (var browser = Browser())
        {
            await browser.RegisterAsync("Forgetful Ltd", email);
        }

        using var visitor = Browser();
        var requested = await visitor.RequestPasswordResetAsync(email);

        // Both steps redirect rather than answer in place, so a refresh cannot resubmit either one.
        Assert.Contains("ForgotPasswordConfirmation", Location(requested), StringComparison.Ordinal);

        var resetPath = ResetPathFrom(Assert.Single(_mail.Sent).Body);
        var reset = await visitor.ResetPasswordAsync(resetPath, email, _newPassword);

        Assert.Contains("ResetPasswordConfirmation", Location(reset), StringComparison.Ordinal);

        using var returning = Browser();
        await returning.SignInAsync(email, _newPassword);

        // Reaching a page that requires an account is the only proof the new password actually works.
        var dashboard = await returning.GetResponseAsync("/dashboard");

        Assert.Equal(HttpStatusCode.OK, dashboard.StatusCode);
    }

    [Fact]
    public async Task AnAddressWithNoAccountGetsTheSameAnswerAndNoMail()
    {
        var known = Email();

        using (var browser = Browser())
        {
            await browser.RegisterAsync("Known Ltd", known);
        }

        using var visitor = Browser();
        var forKnown = await visitor.RequestPasswordResetAsync(known);
        var sentSoFar = _mail.Sent.Count;
        var forStranger = await visitor.RequestPasswordResetAsync(Email());

        // A different page, wording or status for an unknown address would let anyone check whether a
        // given person is a customer, one address at a time.
        Assert.Equal(forKnown.StatusCode, forStranger.StatusCode);
        Assert.Equal(
            await forKnown.Content.ReadAsStringAsync(),
            await forStranger.Content.ReadAsStringAsync());
        Assert.Equal(sentSoFar, _mail.Sent.Count);
    }

    [Fact]
    public async Task AResetLinkCannotBeUsedASecondTime()
    {
        var email = Email();

        using (var browser = Browser())
        {
            await browser.RegisterAsync("Once Only", email);
        }

        using var visitor = Browser();
        await visitor.RequestPasswordResetAsync(email);

        var resetPath = ResetPathFrom(Assert.Single(_mail.Sent).Body);

        await visitor.ResetPasswordAsync(resetPath, email, _newPassword);

        var replayed = await visitor.ResetPasswordAsync(resetPath, email, "Third!Passw0rd");
        var body = await replayed.Content.ReadAsStringAsync();

        // A spent link is worthless to anyone who later reads the mailbox.
        Assert.Contains("Invalid token", body, StringComparison.OrdinalIgnoreCase);

        using var returning = Browser();
        await returning.SignInAsync(email, "Third!Passw0rd");

        Assert.Equal(HttpStatusCode.Found, (await returning.GetResponseAsync("/dashboard")).StatusCode);
    }

    public void Dispose() => _application.Dispose();

    private PulseBrowser Browser() =>
        new(_application
            .WithWebHostBuilder(builder =>
                builder.ConfigureTestServices(services => services.AddSingleton<IEmailSender>(_mail)))
            .CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }));

    private string Email() =>
        FormattableString.Invariant($"forgot{Interlocked.Increment(ref _accounts)}-{Guid.NewGuid():N}@example.com");

    private static string Location(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);

        return response.Headers.Location?.ToString() ?? string.Empty;
    }

    private static string ResetPathFrom(string body)
    {
        var match = ResetLink().Match(body);

        Assert.True(match.Success, $"The reset mail carries no link:\n{body}");

        return match.Value[match.Value.IndexOf("/Identity", StringComparison.Ordinal)..];
    }

    [GeneratedRegex(@"https?://[^\s]*/Identity/Account/ResetPassword[^\s]*")]
    private static partial Regex ResetLink();
}
