using Pulse.Web.Domain;

namespace Pulse.Web.Demo;

public sealed record DemoSite(Guid Id, string Name);

public sealed record DemoCheck(Guid Id, Guid SiteId, string Path, int? DegradedMs, string? ExpectContent);

public static class DemoData
{
    public const string ExpectedContent = "Pulse demo OK";
    public const string SeedOrigin = "seed";
    public const string LiveOrigin = "local";

    public const int HistoryHours = 30 * 24;
    public const int IntervalSeconds = 30;
    public const int TimeoutMs = 5000;
    public const int RetryDelaySeconds = 30;
    public const int FailureThreshold = 2;

    public static readonly Guid TenantId = new("d1b9f4e0-0000-4000-8000-000000000001");

    public static readonly DemoSite Primary = new(new("d1b9f4e0-0000-4000-8000-000000000010"), "pulse-demo.local");
    public static readonly DemoSite Secondary = new(new("d1b9f4e0-0000-4000-8000-000000000020"), "shop.example.com");

    public static readonly IReadOnlyList<DemoSite> Sites = [Primary, Secondary];

    public static readonly IReadOnlyList<DemoCheck> Checks =
    [
        new(new("d1b9f4e0-0000-4000-8000-000000000011"), Primary.Id, "/demo/healthy", null, null),
        new(new("d1b9f4e0-0000-4000-8000-000000000012"), Primary.Id, "/demo/slow", 1000, null),
        new(new("d1b9f4e0-0000-4000-8000-000000000013"), Primary.Id, "/demo/flaky", null, null),
        new(new("d1b9f4e0-0000-4000-8000-000000000014"), Primary.Id, "/demo/flap", null, null),
        new(new("d1b9f4e0-0000-4000-8000-000000000015"), Primary.Id, "/demo/missing-content", null, ExpectedContent),
        new(new("d1b9f4e0-0000-4000-8000-000000000021"), Secondary.Id, "/demo/healthy", null, null),
        new(new("d1b9f4e0-0000-4000-8000-000000000022"), Secondary.Id, "/demo/slow", 1000, null),
        new(new("d1b9f4e0-0000-4000-8000-000000000023"), Secondary.Id, "/demo/flaky", null, null),
    ];

    public static Tenant Tenant(DateTimeOffset createdAt) => new()
    {
        Id = TenantId,
        Name = "Demo",
        Plan = PlanTier.Professional,
        IsActive = true,
        CreatedAt = createdAt,
    };
}
