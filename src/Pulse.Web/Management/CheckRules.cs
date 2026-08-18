using System.Globalization;
using Pulse.Web.Domain;

namespace Pulse.Web.Management;

// These mirror the database check constraints so a person sees a field error rather than a 500;
// the constraints remain the backstop.
public static class CheckRules
{
    public const int MinIntervalSeconds = 30;
    public const int MaxIntervalSeconds = 3600;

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

        if (form.RetryDelaySeconds > form.IntervalSeconds)
        {
            errors.Add(new FieldError(
                nameof(CheckFormViewModel.RetryDelaySeconds),
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Retry delay cannot exceed the interval of {form.IntervalSeconds} seconds.")));
        }

        if (form.TimeoutMs >= form.RetryDelaySeconds * 1000)
        {
            errors.Add(new FieldError(
                nameof(CheckFormViewModel.TimeoutMs),
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Timeout must be under the retry delay of {form.RetryDelaySeconds} seconds.")));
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
