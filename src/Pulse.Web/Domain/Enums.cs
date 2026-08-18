namespace Pulse.Web.Domain;

public enum PlanTier
{
    Free,
    Professional,
    Enterprise,
}

public enum CheckKind
{
    Http,
    Tcp,
}

public enum CheckScheme
{
    Http,
    Https,
}

public enum CheckStatus
{
    Pending,
    Up,
    Degraded,
    Down,
    Paused,
    Maintenance,
    Unknown,
}

public enum ErrorKind
{
    Dns,
    Tcp,
    Tls,
    Timeout,
    Http,
    Content,
    Blocked,
}

public enum ResolutionReason
{
    Recovered,
    Disabled,
    Deleted,
    Maintenance,
    ManualClose,
}
