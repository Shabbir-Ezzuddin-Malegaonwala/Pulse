using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Pulse.Web.Tests;

public sealed partial class ViewBoundaryTests
{
    [Fact]
    public void NoViewReferencesTheDatabaseOrADomainEntity()
    {
        var offenders = Offenders(ViewsDirectory());

        Assert.True(
            offenders.Count == 0,
            "A view renders decided state, it never derives it. Offending files: " + string.Join(", ", offenders));
    }

    [Fact]
    public void TheScanFailsWhenAViewReferencesADomainEntity()
    {
        var directory = Directory.CreateTempSubdirectory();

        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "Offender.cshtml"), "@{ var worst = new Site(); }");
            File.WriteAllText(Path.Combine(directory.FullName, "Context.cshtml"), "@inject ApplicationDbContext Db");
            File.WriteAllText(
                Path.Combine(directory.FullName, "Innocent.cshtml"),
                "@Model.Availability.Headline @StatusBadges.For(Model.Availability.Overall) @foreach (var card in Model.AffectedSites) { <b>@card.Name</b> }");

            // Prose that names the vocabulary is not derived state. The glossary exists to write these
            // words down, and a scan that cannot tell it from a database call would force the one page
            // whose subject is the words to avoid using them.
            File.WriteAllText(
                Path.Combine(directory.FullName, "Vocabulary.cshtml"),
                "<td><strong>Site</strong></td><td><strong>Check</strong></td><td><strong>Incident</strong></td>");

            Assert.Equal(["Context.cshtml", "Offender.cshtml"], Offenders(directory.FullName));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static List<string> Offenders(string directory) =>
        [.. Directory.EnumerateFiles(directory, "*.cshtml", SearchOption.AllDirectories)
            .Where(file => DerivedState().IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetFileName(file)!)
            .OrderBy(name => name, StringComparer.Ordinal)];

    // Identifier boundaries, so CheckStatus and SiteCardViewModel stay legal: they are values, not
    // entities. The trailing lookahead is what separates code from prose: an entity in a view is
    // always followed by a member access, a constructor call or a generic close, whereas the glossary
    // page legitimately writes <strong>Site</strong> because defining the vocabulary is its whole job.
    // Scanning for the bare word failed that page, which is the same false alarm as a document being
    // flagged for naming the thing it forbids.
    [GeneratedRegex(@"(?<![A-Za-z0-9_])(?:ApplicationDbContext|(?:CheckResult|Check|Site|Incident)(?=\s*[.(>]))")]
    private static partial Regex DerivedState();

    private static string ViewsDirectory([CallerFilePath] string thisFile = "")
    {
        var repositoryRoot = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));
        var path = Path.Combine(repositoryRoot, "src", "Pulse.Web", "Views");

        Assert.True(Directory.Exists(path), $"Views not found at {path}; this test needs updating.");

        return path;
    }
}
