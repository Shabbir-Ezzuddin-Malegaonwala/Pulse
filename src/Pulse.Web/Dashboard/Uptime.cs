using Pulse.Web.Domain;

namespace Pulse.Web.Dashboard;

// Three spans, and the difference between them is where two published-number defects came from.
//
// `Label` is the window the figure is shown under - "90 days". It is what the reader takes the number
// to be a claim about, so it is what decides whether we are entitled to print one at all.
//
// `Measurable` is how much of that window could possibly have been measured: a check created six
// minutes ago cannot have ninety days behind it whatever it does.
//
// `Measured` is what was actually measured, and can never exceed `Measurable`.
public sealed record Coverage(
    TimeSpan Label,
    TimeSpan Measurable,
    TimeSpan Measured,
    TimeSpan Downtime,
    bool EverAnswered = true)
{
    // A figure carrying the label "30 days" is read as a claim about 30 days. Computed from a few
    // minutes it is arithmetically correct and still misleading, because the reader cannot see how
    // little stands behind it. Below this share of the LABEL there is no figure to give.
    private const double _speaksForTheWindow = 0.01;

    // An address that has never once answered has no availability to report. Saying "0%" would be a
    // measurement of a working state departing, and there was never a working state - the badge beside
    // it already says "Never answered", and a row asserting both is a row that contradicts itself.
    public double? Percentage =>
        !EverAnswered || Measured <= TimeSpan.Zero || Measured < Label * _speaksForTheWindow
            ? null
            : (Measured - Downtime) / Measured * 100;
}

public static class CoverageNote
{
    // Said in place of a percentage. "Nothing yet" and "not enough yet" are different situations and
    // only one of them is worth waiting through, so they do not share a sentence.
    public static string For(TimeSpan measured, string windowLabel) =>
        measured <= TimeSpan.Zero
            ? "nothing measured in the last " + windowLabel
            : "only " + Elapsed.Describe(measured) + " measured so far, too little to report on " + windowLabel;
}

public static class Uptime
{
    // The same reading of the same rule, for a caller that has had the database do the summing.
    // The public status page cannot walk observations: at the Professional ceiling that is ~648,000
    // rows materialised per render on an anonymous route, which is a denial of service anyone can
    // fire. The database groups and sums instead - a handful of rows - and the judgement of which
    // states count stays here, in one place, because splitting it into SQL is how a status that
    // measures nothing would quietly become availability again.
    //
    // `label` is the window the figure will be shown under. `measurable` is how much of that window
    // the check has existed for. Passing the second where the first belongs is what let a six-minute
    // old check publish "100% over 90 days": the guard compares against the label precisely so that it
    // cannot shrink to fit the data.
    public static Coverage FromTotals(
        IEnumerable<(CheckStatus Status, TimeSpan Total)> totals,
        TimeSpan label,
        TimeSpan measurable,
        bool everAnswered = true)
    {
        var measured = TimeSpan.Zero;
        var downtime = TimeSpan.Zero;

        foreach (var (status, total) in totals)
        {
            if (Measures(status))
            {
                measured += total;
            }

            if (status is CheckStatus.Down)
            {
                downtime += total;
            }
        }

        // Slots are laid on a grid, so they abut rather than overlap and the sum cannot exceed the
        // window - except at each end, where a slot straddles the boundary. Clamping only `measured`
        // and leaving `downtime` alone is what made (measured - downtime) negative, and published
        // MINUS one hundred per cent for a young check whose first probe failed. Both are clamped, and
        // downtime is clamped to measured rather than to the window, because downtime is a part of
        // measured time and can never be more of it than there was.
        var withinReach = measured < measurable ? measured : measurable;

        return new Coverage(label, measurable, withinReach, downtime < withinReach ? downtime : withinReach, everAnswered);
    }

    // Three outcomes, not two. Up and Degraded answered, so they are measured availability. Down
    // answered badly, so it is measured downtime as well. Everything else - never answered, not yet
    // checked, deliberately paused - is not a measurement of the target at all, and counting it as
    // availability is how a check that had never once responded came to publish 100% on a public
    // status page.
    private static bool Measures(CheckStatus status) =>
        status is CheckStatus.Up or CheckStatus.Degraded or CheckStatus.Down;
}
