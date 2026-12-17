using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pulse.Web.Checking;
using Pulse.Web.Domain;
using Pulse.Web.Notifications;

namespace Pulse.Web.Tests;

// EmailNotificationService turns the tenant filter off, then re-applies the tenant by hand. Its own
// comment calls that predicate "the single most important predicate in this file" - and nothing
// asserted it. Deleting it would address every outage alert to every account on the platform,
// leaking one customer's email address and failing site to all the others, while every existing
// test still passed: they assert how MANY messages were sent, never WHO they went to.
[Collection(nameof(PostgresCollectionDefinition))]
public sealed class AlertRecipientTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset _now = new(2026, 9, 9, 12, 0, 0, TimeSpan.Zero);
    private static readonly ProbeOutcome _down = new(CheckStatus.Down, null, 502, ErrorKind.Http, "BadGateway", null);
    private static readonly ProbeOutcome _up = new(CheckStatus.Up, 12, 200, null, null, null);

    [Fact]
    public async Task AnAlertReachesOnlyTheOwningTenantEvenWhenOtherTenantsExist()
    {
        var mine = Guid.NewGuid();
        var theirs = Guid.NewGuid();

        var myEmail = await SeedTenantAsync(mine, "mine.example");
        var theirEmail = await SeedTenantAsync(theirs, "theirs.example");
        var checkId = await SeedCheckAsync(mine);

        var sender = new RecordingEmailSender();

        using (var context = fixture.ContextFor(Guid.Empty))
        {
            await RunAsync(context, sender, checkId, _up, _down, _down);
        }

        var message = Assert.Single(sender.Sent);

        // The assertion that matters is the recipient list, not the count.
        Assert.Equal([myEmail], message.To);
        Assert.DoesNotContain(theirEmail, message.To);
    }

    [Fact]
    public async Task EveryUserOfTheOwningTenantIsToldAndNobodyElseIs()
    {
        var mine = Guid.NewGuid();
        var theirs = Guid.NewGuid();

        var first = await SeedTenantAsync(mine, "shared.example");
        var second = await AddUserAsync(mine);
        await SeedTenantAsync(theirs, "elsewhere.example");
        var checkId = await SeedCheckAsync(mine);

        var sender = new RecordingEmailSender();

        using (var context = fixture.ContextFor(Guid.Empty))
        {
            await RunAsync(context, sender, checkId, _up, _down, _down);
        }

        var recipients = Assert.Single(sender.Sent).To;

        Assert.Equal(2, recipients.Count);
        Assert.Contains(first, recipients);
        Assert.Contains(second, recipients);
    }

    private static async Task RunAsync(
        Pulse.Web.Data.ApplicationDbContext context,
        IEmailSender sender,
        Guid checkId,
        params ProbeOutcome[] outcomes)
    {
        var time = new FixedTimeProvider(_now);
        var runner = new CheckRunner(
            context,
            [new FakeCheckProbe(outcomes)],
            new CheckStateMachine(),
            new ObservationRecorder(context),
            new IncidentService(context),
            new NextRunCalculator(TimeProvider.System),
            new EmailNotificationService(
                context, sender, Options.Create(new EmailOptions()), time,
                NullLogger<EmailNotificationService>.Instance),
            time);

        for (var attempt = 0; attempt < outcomes.Length; attempt++)
        {
            await runner.RunAsync(checkId, _now.AddSeconds(attempt * 60), CancellationToken.None);
        }
    }

    private async Task<string> SeedTenantAsync(Guid tenantId, string siteName)
    {
        using var context = fixture.ContextFor(tenantId);

        context.Tenants.Add(new Tenant
        {
            Id = tenantId,
            Name = siteName,
            Plan = PlanTier.Free,
            IsActive = true,
            CreatedAt = _now,
        });

        await context.SaveChangesAsync();

        return await AddUserAsync(tenantId);
    }

    private async Task<string> AddUserAsync(Guid tenantId)
    {
        using var context = fixture.ContextFor(tenantId);
        var email = FormattableString.Invariant($"person-{Guid.NewGuid():N}@example.com");

        context.Users.Add(new AppUser
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            SecurityStamp = Guid.NewGuid().ToString("N"),
        });

        await context.SaveChangesAsync();

        return email;
    }

    private async Task<Guid> SeedCheckAsync(Guid tenantId)
    {
        using var context = fixture.ContextFor(tenantId);
        var check = new Check
        {
            Id = Guid.NewGuid(),
            Site = new Site { Id = Guid.NewGuid(), Name = $"site-{Guid.NewGuid()}", CreatedAt = _now },
            Kind = CheckKind.Http,
            Scheme = CheckScheme.Https,
            Host = "example.test",
            Path = "/",
            IntervalSeconds = 60,
            TimeoutMs = 5000,
            FailureThreshold = 2,
            IsEnabled = true,
            CreatedAt = _now,
        };

        context.Checks.Add(check);
        context.CheckSchedules.Add(new CheckSchedule
        {
            CheckId = check.Id,
            NextRunAt = _now,
            LatestStatus = CheckStatus.Pending,
        });
        await context.SaveChangesAsync();

        return check.Id;
    }
}
