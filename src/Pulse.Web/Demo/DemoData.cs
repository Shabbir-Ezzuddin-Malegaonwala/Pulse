using Pulse.Web.Domain;

namespace Pulse.Web.Demo;

public sealed record DemoSite(Guid Id, string Name);

public sealed record DemoCheck(
    Guid Id,
    Guid SiteId,
    CheckKind Kind,
    string? Host,
    string? Path,
    int? Port,
    int? DegradedMs,
    string? ExpectContent);

public static class DemoData
{
    public const string ExpectedContent = "Pulse demo OK";
    public const string SeedOrigin = "seed";
    public const string LiveOrigin = "local";

    public const int HistoryHours = 30 * 24;
    public const int IntervalSeconds = 60;
    public const int TimeoutMs = 10000;
    public const int RetryDelaySeconds = 60;
    public const int FailureThreshold = 2;

    public static readonly Guid TenantId = new("d1b9f4e0-0000-4000-8000-000000000001");

    // example.com is reserved by RFC 2606 for exactly this purpose, so monitoring it is legitimate
    // rather than borrowed traffic; entellicore is our own platform.
    private const string _example = "example.com";
    private const string _platform = "dev-ai.entellicore.com";

    // A site is the property a person recognises; the host lives on the check beneath it.
    public static readonly DemoSite Website = new(new("d1b9f4e0-0000-4000-8000-000000000010"), "Acme Storefront");
    public static readonly DemoSite Platform = new(new("d1b9f4e0-0000-4000-8000-000000000020"), "Entellicore Platform");
    public static readonly DemoSite Behaviour = new(new("d1b9f4e0-0000-4000-8000-000000000030"), "Confirmation demonstration");

    public static readonly IReadOnlyList<DemoSite> Sites = [Website, Platform, Behaviour];

    // Real addresses on the public internet, so the account reads like a customer's rather than like
    // the application watching itself. The 404 is a genuine, repeatable failure on a real host, which
    // is why nothing here needs to be staged.
    public static readonly IReadOnlyList<DemoCheck> Checks =
    [
        new(new("d1b9f4e0-0000-4000-8000-000000000011"), Website.Id, CheckKind.Http, _example, "/", null, null, "Example Domain"),
        new(new("d1b9f4e0-0000-4000-8000-000000000012"), Website.Id, CheckKind.Tcp, _example, null, 443, null, null),
        new(new("d1b9f4e0-0000-4000-8000-000000000013"), Website.Id, CheckKind.Http, _example, "/checkout", null, null, null),
        new(new("d1b9f4e0-0000-4000-8000-000000000021"), Platform.Id, CheckKind.Http, _platform, "/", null, 2000, null),
        new(new("d1b9f4e0-0000-4000-8000-000000000022"), Platform.Id, CheckKind.Tcp, _platform, null, 443, null, null),
        new(new("d1b9f4e0-0000-4000-8000-000000000023"), Platform.Id, CheckKind.Http, _platform, "/health", null, null, null),

        // The only local target. A failure that recovers before the threshold is the one behaviour no
        // real host will reproduce on demand, and it is the behaviour worth showing.
        new(new("d1b9f4e0-0000-4000-8000-000000000031"), Behaviour.Id, CheckKind.Http, null, "/demo/flap", null, null, null),
    ];

    public static readonly IReadOnlyList<Guid> SiteIds = [.. Sites.Select(s => s.Id)];

    public static readonly IReadOnlyList<Guid> CheckIds = [.. Checks.Select(c => c.Id)];

    public static Tenant Tenant(DateTimeOffset createdAt) => new()
    {
        Id = TenantId,
        Name = "Demo account",
        Plan = PlanTier.Professional,
        IsActive = true,
        CreatedAt = createdAt,
    };
}
