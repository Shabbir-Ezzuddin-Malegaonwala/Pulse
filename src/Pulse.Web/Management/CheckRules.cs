using System.Globalization;
using Pulse.Web.Domain;

namespace Pulse.Web.Management;

// These mirror the database check constraints so a person sees a field error rather than a 500;
// the constraints remain the backstop.
public static class CheckRules
{
    public const int MinIntervalSeconds = 30;
    public const int MaxIntervalSeconds = 3600;

    // The timeout used to be bounded only as a side effect of a retry-delay field nothing read.
    // Removing that field would have left the timeout unbounded, so it gains a bound of its own -
    // and a better one: a timeout longer than the interval is incoherent, because the next run
    // would begin before this one finished. Sixty seconds is already far beyond any page a
    // customer would wait for.
    public const int MinTimeoutMs = 1000;
    public const int MaxTimeoutMs = 60000;

    public static IReadOnlyList<FieldError> Validate(CheckFormViewModel form)
    {
        var errors = new List<FieldError>();

        if (form.IntervalSeconds is < MinIntervalSeconds or > MaxIntervalSeconds)
        {
            errors.Add(new FieldError(
                nameof(CheckFormViewModel.IntervalSeconds),
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Interval must be between {MinIntervalSeconds} and {MaxIntervalSeconds} seconds.")));
        }

        if (form.FailureThreshold < 1)
        {
            errors.Add(new FieldError(
                nameof(CheckFormViewModel.FailureThreshold),
                "Failure threshold must be at least one failure."));
        }

        if (form.TimeoutMs is < MinTimeoutMs or > MaxTimeoutMs)
        {
            errors.Add(new FieldError(
                nameof(CheckFormViewModel.TimeoutMs),
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Timeout must be between {MinTimeoutMs} and {MaxTimeoutMs} milliseconds.")));
        }
        else if (form.TimeoutMs > form.IntervalSeconds * 1000)
        {
            errors.Add(new FieldError(
                nameof(CheckFormViewModel.TimeoutMs),
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Timeout cannot exceed the interval of {form.IntervalSeconds} seconds.")));
        }

        if (form.Kind is CheckKind.Tcp)
        {
            if (string.IsNullOrWhiteSpace(form.Host))
            {
                errors.Add(new FieldError(nameof(CheckFormViewModel.Host), "Enter the host to connect to."));
            }

            if (form.Port is null)
            {
                errors.Add(new FieldError(nameof(CheckFormViewModel.Port), "Enter the port to connect to."));
            }
        }

        return errors;
    }
}
