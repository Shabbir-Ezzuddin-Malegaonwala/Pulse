namespace Pulse.Web.Marketing;

// Who we are and how to reach us, from configuration rather than from the markup. A contact page is
// the one place a fabricated detail does real harm: a person who writes to an address that nobody
// reads concludes the product is abandoned. So the page states what is configured, and when nothing
// is configured it says that plainly instead of printing a plausible-looking address.
public sealed class ContactOptions
{
    public const string Section = "Contact";

    public string Organisation { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string Location { get; set; } = string.Empty;

    public string ResponseTime { get; set; } = "within two working days";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Email);
}
