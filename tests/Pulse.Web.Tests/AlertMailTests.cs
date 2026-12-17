using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pulse.Web.Checking;
using Pulse.Web.Data;
using Pulse.Web.Domain;
using Pulse.Web.Notifications;

namespace Pulse.Web.Tests;

[Collection(nameof(PostgresCollectionDefinition))]
public sealed class AlertMailTests(PostgresFixture fixture) : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 8, 18, 12, 0, 0, TimeSpan.Zero);
    private static readonly ProbeOutcome _down = new(CheckStatus.Down, null, 502, ErrorKind.Http, "BadGateway", null);
    private static readonly ProbeOutcome _up = new(CheckStatus.Up, 12, 200, null, null, null);

    private readonly PulseApplication _application = new(fixture.ConnectionString);
    private readonly Guid _tenant = Guid.NewGuid();

    [Fact]
    public void WithoutAnSmtpHostTheApplicationDeliversToFiles()
    {
        using var scope = _application.Services.CreateScope();

        Assert.True(string.IsNullOrWhiteSpace(
            scope.ServiceProvider.GetRequiredService<IConfiguration>()["Email:Host"]));

        Assert.IsType<FileEmailSender>(scope.ServiceProvider.GetRequiredService<IEmailSender>());
    }

    [Fact]
    public async Task TheFileSenderWritesAnEmlNamingTheTargetAndTheFailure()
    {
        var folder = Directory.CreateTempSubdirectory();

        try
        {
            var checkId = await SeedAsync();
            using var context = fixture.ContextFor(Guid.Empty);
            var sender = new FileEmailSender(
                Options.Create(new EmailOptions { Directory = folder.FullName }),
                new FakeHostEnvironment(folder.FullName),
                new FixedTimeProvider(_now),
                NullLogger<FileEmailSender>.Instance);

            await RunAsync(context, sender, checkId, _up, _down, _down);

            var eml = await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(folder.FullName, "*.eml")));

            Assert.Contains("Subject: [Pulse] DOWN: alerting.example example.test/", eml, StringComparison.Ordinal);
            Assert.Contains("example.test/ on alerting.example is down.", eml, StringComparison.Ordinal);
            Assert.Contains("HTTP 502", eml, StringComparison.Ordinal);
            Assert.Contains("/checks/" + checkId.ToString(), eml, StringComparison.Ordinal);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task AnIncidentOpeningSendsOneMessageAndAFurtherFailureSendsNone()
    {
        var checkId = await SeedAsync();
        var sender = new RecordingEmailSender();

        using var context = fixture.ContextFor(Guid.Empty);
        await RunAsync(context, sender, checkId, _up, _down, _down, _down);

        var opened = Assert.Single(sender.Sent);

        Assert.StartsWith("[Pulse] DOWN: alerting.example example.test/", opened.Subject, StringComparison.Ordinal);
        Assert.Contains("Down for:", opened.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClosingAnIncidentSendsARecoveryStatingTheOutageDuration()
    {
        var checkId = await SeedAsync();
        var sender = new RecordingEmailSender();

        using var context = fixture.ContextFor(Guid.Empty);
        await RunAsync(context, sender, checkId, _up, _down, _down, _up);

        Assert.Equal(2, sender.Sent.Count);

        var recovered = sender.Sent[1];

        Assert.StartsWith("[Pulse] RECOVERED: alerting.example example.test/", recovered.Subject, StringComparison.Ordinal);
        Assert.Contains("is responding again.", recovered.Body, StringComparison.Ordinal);
        // Slots 60 and 120 failed; the address answered again at 180. Two minutes, read from the
        // observations themselves rather than derived from the check's current interval.
        Assert.Contains("Total outage: 2 minutes", recovered.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASenderThatFailsIsLoggedRatherThanThrownOutOfTheNotificationPath()
    {
        var checkId = await SeedAsync();

        using var context = fixture.ContextFor(Guid.Empty);
        await RunAsync(context, new RecordingEmailSender(fails: true), checkId, _up, _down, _down);

        using var reader = fixture.ContextFor(_tenant);
        var incident = Assert.Single(await reader.Incidents.Where(i => i.CheckId == checkId).ToListAsync());

        Assert.NotNull(incident.NotifiedAt);
        Assert.Null(incident.ResolvedAt);
    }

    public void Dispose() => _application.Dispose();

    private static async Task RunAsync(
        ApplicationDbContext context,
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
            new NextRunCalculator(time),
            new EmailNotificationService(
                context,
                sender,
                Options.Create(new EmailOptions()),
                time,
                NullLogger<EmailNotificationService>.Instance),
            time);

        // The clock moves with the slots. An observation cannot be scheduled after the moment it was
        // taken, and a fixture in which it can produced durations that no real run could.
        for (var attempt = 0; attempt < outcomes.Length; attempt++)
        {
            time.Now = _now.AddSeconds(attempt * 60);

            await runner.RunAsync(checkId, time.Now, CancellationToken.None);
        }
    }

    private async Task<Guid> SeedAsync()
    {
        using var context = fixture.ContextFor(_tenant);

        context.Tenants.Add(new Tenant
        {
            Id = _tenant,
            Name = "Alerting",
            Plan = PlanTier.Free,
            IsActive = true,
            CreatedAt = _now,
        });

        var email = FormattableString.Invariant($"on-call-{_tenant:N}@example.com");
        context.Users.Add(new AppUser
        {
            Id = Guid.NewGuid(),
            TenantId = _tenant,
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            SecurityStamp = Guid.NewGuid().ToString("N"),
        });

        var check = new Check
        {
            Id = Guid.NewGuid(),
            Site = new Site { Id = Guid.NewGuid(), Name = "alerting.example", CreatedAt = _now },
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
