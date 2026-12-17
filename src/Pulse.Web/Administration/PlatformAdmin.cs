namespace Pulse.Web.Administration;

// The platform administrator sees every account and everything in it. That is a deliberate decision,
// not an oversight: when something goes wrong, every customer arrives at the administrator, and an
// administrator who cannot see the data cannot answer them.
//
// It inverts the rule the rest of this codebase is built on - no account may read another's - so two
// things hold it in place. The role can only be granted from configuration at start-up, never by
// signing up or by anything a request can reach. And every cross-tenant read is recorded, which
// exists to help the administrator rather than to restrain them: when a customer asks "what happened
// on my account", the record is what answers.
public static class PlatformAdmin
{
    public const string Role = "platform-admin";

    public const string Policy = "platform-admin";
}

public sealed class PlatformAdminOptions
{
    public const string Section = "PlatformAdmin";

    // The email address that is granted the role at start-up. Empty means no administrator exists on
    // this deployment, which is the correct default: an unconfigured deployment must not ship with a
    // door that sees everything.
    public string Email { get; set; } = string.Empty;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Email);
}
