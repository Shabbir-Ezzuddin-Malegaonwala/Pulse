using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pulse.Web.Domain;

namespace Pulse.Web.Tests;

// The original defect was not that the rule was wrong. It was that the sentence shown to the user
// and the rule enforced on them were different numbers, in different files, neither aware of the
// other. Nothing about password strength would have caught that; only comparing the two does.
[Collection(nameof(PostgresCollectionDefinition))]
public sealed partial class PasswordRuleTests(PostgresFixture fixture) : IDisposable
{
    private readonly PulseApplication _application = new(fixture.ConnectionString);

    [Fact]
    public void TheHintNamesTheNumberTheSystemEnforces()
    {
        var stated = DigitsIn().Match(PasswordRules.Hint);

        Assert.True(stated.Success, $"The hint states no number: '{PasswordRules.Hint}'");
        Assert.Equal(PasswordRules.MinimumLength, int.Parse(stated.Value, null));
    }

    [Fact]
    public void IdentityEnforcesExactlyWhatTheRuleDeclares()
    {
        using var scope = _application.Services.CreateScope();
        var options = scope.ServiceProvider.GetRequiredService<IOptions<IdentityOptions>>().Value.Password;

        Assert.Equal(PasswordRules.MinimumLength, options.RequiredLength);
        Assert.Equal(PasswordRules.RequiresDigit, options.RequireDigit);
        Assert.Equal(PasswordRules.RequiresUppercase, options.RequireUppercase);
        Assert.Equal(PasswordRules.RequiresLowercase, options.RequireLowercase);
        Assert.Equal(PasswordRules.RequiresNonAlphanumeric, options.RequireNonAlphanumeric);
    }

    [Fact]
    public void TheHintPromisesNoRuleTheSystemDoesNotHave()
    {
        // A hint mentioning capitals or symbols while the system asks for neither is the same class
        // of defect as the original, pointing the other way.
        var hint = PasswordRules.Hint.ToLowerInvariant();

        if (!PasswordRules.RequiresUppercase)
        {
            Assert.DoesNotContain("capital", hint, StringComparison.Ordinal);
            Assert.DoesNotContain("uppercase", hint, StringComparison.Ordinal);
        }

        if (!PasswordRules.RequiresNonAlphanumeric)
        {
            Assert.DoesNotContain("symbol", hint, StringComparison.Ordinal);
            Assert.DoesNotContain("special", hint, StringComparison.Ordinal);
        }

        if (!PasswordRules.RequiresDigit)
        {
            Assert.DoesNotContain("number", hint, StringComparison.Ordinal);
            Assert.DoesNotContain("digit", hint, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TheSignUpFormShowsTheSameSentence()
    {
        using var client = _application.CreateClient();

        var page = await client.GetStringAsync(new Uri("/Identity/Account/Register", UriKind.Relative));

        Assert.Contains(PasswordRules.Hint, page, StringComparison.Ordinal);
    }

    public void Dispose() => _application.Dispose();

    [GeneratedRegex(@"\d+")]
    private static partial Regex DigitsIn();
}
