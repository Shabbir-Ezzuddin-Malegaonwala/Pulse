using Pulse.Web.Domain;
using Pulse.Web.Management;

namespace Pulse.Web.Tests;

// RetryDelaySeconds was read by nothing, but the constraint "TimeoutMs < RetryDelaySeconds * 1000"
// was the only bound the timeout had. Deleting the field without replacing that bound would have
// left a timeout of any size accepted, which is worse than the dead field ever was.
public sealed class CheckRuleBoundsTests
{
    private static CheckFormViewModel Form(int timeoutMs, int intervalSeconds = 60) => new()
    {
        Kind = CheckKind.Http,
        Url = "https://example.com/",
        IntervalSeconds = intervalSeconds,
        TimeoutMs = timeoutMs,
        FailureThreshold = 2,
    };

    [Theory]
    [InlineData(999)]
    [InlineData(60_001)]
    [InlineData(999_999)]
    public void ATimeoutOutsideTheBoundsIsRefused(int timeoutMs)
    {
        var errors = CheckRules.Validate(Form(timeoutMs));

        Assert.Contains(errors, e => e.Field == nameof(CheckFormViewModel.TimeoutMs));
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(5000)]
    [InlineData(60_000)]
    public void ATimeoutInsideTheBoundsIsAccepted(int timeoutMs)
    {
        var errors = CheckRules.Validate(Form(timeoutMs, intervalSeconds: 3600));

        Assert.DoesNotContain(errors, e => e.Field == nameof(CheckFormViewModel.TimeoutMs));
    }

    [Fact]
    public void ATimeoutLongerThanTheIntervalIsRefused()
    {
        // Incoherent rather than merely large: the next run would begin before this one finished.
        var errors = CheckRules.Validate(Form(timeoutMs: 45_000, intervalSeconds: 30));

        Assert.Contains(errors, e => e.Field == nameof(CheckFormViewModel.TimeoutMs));
    }

    [Fact]
    public void TheRefusalNamesTheBoundsRatherThanJustRefusing()
    {
        var error = Assert.Single(
            CheckRules.Validate(Form(timeoutMs: 999_999)),
            e => e.Field == nameof(CheckFormViewModel.TimeoutMs));

        Assert.Contains(CheckRules.MinTimeoutMs.ToString(null as IFormatProvider), error.Message, StringComparison.Ordinal);
        Assert.Contains(CheckRules.MaxTimeoutMs.ToString(null as IFormatProvider), error.Message, StringComparison.Ordinal);
    }
}
