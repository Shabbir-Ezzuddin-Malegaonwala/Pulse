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

    // Identifier boundaries, so CheckStatus and SiteCardViewModel stay legal: they are values, not entities.
    [GeneratedRegex(@"(?<![A-Za-z0-9_])(ApplicationDbContext|CheckResult|Check|Site|Incident)(?![A-Za-z0-9_])")]
    private static partial Regex DerivedState();

    private static string ViewsDirectory([CallerFilePath] string thisFile = "")
    {
        var repositoryRoot = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));
        var path = Path.Combine(repositoryRoot, "src", "Pulse.Web", "Views");

        Assert.True(Directory.Exists(path), $"Views not found at {path}; this test needs updating.");

        return path;
    }
}
