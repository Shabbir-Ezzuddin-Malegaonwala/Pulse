using System.Runtime.CompilerServices;

namespace Pulse.Web.Tests;

public sealed class SchedulerBoundaryTests
{
    // The scheduler decides WHEN a check runs. It must not know how one is executed or what
    // results from it, and resolving a service from the scope hides that as effectively as
    // injecting it, so this reads the source rather than the constructor.
    private static readonly string[] _forbidden =
    [
        "IIncidentService",
        "INotificationService",
        "IObservationRecorder",
        "ICheckProbe",
        "ICheckStateMachine",
        "IEndpointValidator",
        "HttpClient",
        "ErrorKind",
        "CheckStatus",
        "Incident",
    ];

    [Fact]
    public void TheSchedulerDoesNotKnowHowChecksAreExecutedOrWhatResultsFromThem()
    {
        var source = File.ReadAllText(SchedulerSourcePath());

        var leaked = _forbidden.Where(name => source.Contains(name, StringComparison.Ordinal)).ToArray();

        Assert.True(
            leaked.Length == 0,
            $"CheckSchedulerService must not reference: {string.Join(", ", leaked)}. " +
            "Move the behaviour behind ICheckRunner instead.");
    }

    private static string SchedulerSourcePath([CallerFilePath] string thisFile = "")
    {
        var repositoryRoot = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));
        var path = Path.Combine(repositoryRoot, "src", "Pulse.Web", "Checking", "CheckSchedulerService.cs");

        Assert.True(File.Exists(path), $"Scheduler source not found at {path}; this test needs updating.");

        return path;
    }
}
