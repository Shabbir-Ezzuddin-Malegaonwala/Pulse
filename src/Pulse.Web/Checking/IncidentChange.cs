namespace Pulse.Web.Checking;

public enum IncidentChangeKind
{
    Opened,
    Resolved,
}

public sealed record IncidentChange(Guid IncidentId, IncidentChangeKind Kind);
