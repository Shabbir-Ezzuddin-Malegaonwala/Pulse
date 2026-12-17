using Pulse.Web.Domain;

namespace Pulse.Web.Administration;

public sealed record PlatformOverviewViewModel(
    int Accounts,
    int SuspendedAccounts,
    int Checks,
    int OpenIncidents,
    long Results,
    DateTimeOffset? LastCycleAt,
    bool SchedulerRunning,
    int ChecksOverdue,
    IReadOnlyList<AccountRowViewModel> Busiest,
    IReadOnlyList<AdminActionRowViewModel> RecentActions);

public sealed record AccountRowViewModel(
    Guid TenantId,
    string Name,
    PlanTier Plan,
    bool IsActive,
    int Checks,
    int CheckLimit,
    int OpenIncidents,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastResultAt)
{
    // Stated rather than left to the reader: a plan whose quota is full is the one that generates a
    // support message, and it is what an administrator is scanning this list for.
    public bool AtLimit => Checks >= CheckLimit;
}

public sealed record AccountDetailViewModel(
    AccountRowViewModel Account,
    IReadOnlyList<AccountUserViewModel> Users,
    IReadOnlyList<AccountSiteViewModel> Sites,
    IReadOnlyList<AccountIncidentViewModel> Incidents);

public sealed record AccountUserViewModel(string Email, bool EmailConfirmed, DateTimeOffset? LockoutEnd);

public sealed record AccountSiteViewModel(string Name, IReadOnlyList<AccountCheckViewModel> Checks);

public sealed record AccountCheckViewModel(
    Guid Id,
    string Target,
    CheckStatus Status,
    bool IsEnabled,
    bool IsPublic,
    int IntervalSeconds,
    DateTimeOffset? LastRunAt,
    string LatestDetail);

public sealed record AccountIncidentViewModel(
    string Target,
    DateTimeOffset StartedAt,
    DateTimeOffset? ResolvedAt,
    ResolutionReason? ResolutionReason,
    ErrorKind? LastErrorKind);

public sealed record AdminActionRowViewModel(
    string AdministratorEmail,
    AdminActionKind Kind,
    string TenantName,
    string Detail,
    DateTimeOffset At);
