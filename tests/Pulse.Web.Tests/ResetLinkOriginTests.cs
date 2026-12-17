using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Web.Notifications;

namespace Pulse.Web.Tests;

// A reset link assembled from the request's own Host header is an account-takeover primitive: post
// the form with Host: attacker.example and the victim receives a genuine Pulse email pointing at a
// host the attacker controls, carrying a valid single-use token for the victim's account.
//
// The assertion is on the configured origin rather than on the attacker's header, because a test
// server may normalise the header and a test that cannot observe the difference is not a test. This
// one distinguishes the two implementations whatever the transport does: the fixed code ignores the
// request entirely, so the link can only begin with the configured address.
[Collection(nameof(PostgresCollectionDefinition))]
public sealed class ResetLinkOriginTests(PostgresFixture fixture) : IDisposable
{
    private const string _configured = "https://pulse.example";

    private readonly RecordingEmailSender _mail = new();
    private readonly PulseApplication _application = new(fixture.ConnectionString);

    [Fact]
    public async Task TheResetLinkComesFromConfigurationAndNotFromTheRequest()
    {
        var email = FormattableString.Invariant($"reset-{Guid.NewGuid():N}@example.com");

        using (var browser = new PulseBrowser(Configured().CreateClient()))
        {
            await browser.RegisterAsync("Host Header", email);
        }

        using (var visitor = new PulseBrowser(Configured().CreateClient()))
        {
            await visitor.RequestPasswordResetAsync(email);
        }

        var body = Assert.Single(_mail.Sent).Body;
        var link = body
            .Split('\n')
            .Select(l => l.Trim())
            .First(l => l.Contains("ResetPassword", StringComparison.Ordinal));

        Assert.StartsWith(_configured, link, StringComparison.Ordinal);
        Assert.DoesNotContain("localhost", link, StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose() => _application.Dispose();

    private WebApplicationFactory<Program> Configured() =>
        _application.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IEmailSender>(_mail);
                services.Configure<EmailOptions>(o => o.BaseUrl = _configured);
            }));
}
