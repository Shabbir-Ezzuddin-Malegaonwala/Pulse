
namespace Pulse.Web.Administration;

// What an administrator did, to whom, and why. Deliberately NOT ITenantScoped: it belongs to the
// platform rather than to any account, and it must survive the account it refers to.
public sealed class AdminAction
{
    public Guid Id { get; set; }

    public required string AdministratorEmail { get; set; }

    public AdminActionKind Kind { get; set; }

    public Guid? TenantId { get; set; }

    // Kept as text rather than a foreign key, so the record still reads correctly after the account
    // it names has been removed. An audit row that turns into an orphaned identifier explains nothing.
    public string TenantName { get; set; } = string.Empty;

    public string Detail { get; set; } = string.Empty;

    public DateTimeOffset At { get; set; }
}

public enum AdminActionKind
{
    ViewedAccount,
    ChangedPlan,
    Suspended,
    Restored,
}
