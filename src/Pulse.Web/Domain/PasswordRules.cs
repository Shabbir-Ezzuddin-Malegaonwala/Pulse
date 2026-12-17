namespace Pulse.Web.Domain;

// The password rule lived in three places at once - the hint under the field, the validation
// attribute, and the framework defaults - and all three disagreed. Someone signing up was told
// "at least six characters" and then refused for having no capital letter. One source now, read by
// the form, the model and Identity alike, with a test asserting they still agree.
public static class PasswordRules
{
    public const int MinimumLength = 10;
    public const int MaximumLength = 128;

    // Composition rules push people towards "Password1!", which is weaker than a long ordinary
    // phrase and far harder to remember. Length is the property that actually resists guessing.
    public const bool RequiresDigit = false;
    public const bool RequiresUppercase = false;
    public const bool RequiresLowercase = false;
    public const bool RequiresNonAlphanumeric = false;

    // Shown verbatim beneath the field. A test asserts this sentence names the same number the
    // system enforces, because the two drifting apart is the original defect.
    public const string Hint = "At least 10 characters. Longer is better than complicated.";
}
