using System.Globalization;
using Pulse.Web.Domain;

namespace Pulse.Web.Dashboard;

public static class Wording
{
    public static string CheckName(CheckKind kind, string host, string? path, int? port) =>
        kind is CheckKind.Tcp
            ? string.Create(CultureInfo.InvariantCulture, $"{host}:{port}")
            : host + (path ?? "/");

    public static string Outcome(CheckStatus status, int? responseMs, int? statusCode, ErrorKind? errorKind) => status switch
    {
        CheckStatus.Up when responseMs is int ms => string.Create(CultureInfo.InvariantCulture, $"Responded in {ms} ms"),
        CheckStatus.Up => "Responded",
        CheckStatus.Degraded when responseMs is int ms => string.Create(CultureInfo.InvariantCulture, $"Slow: {ms} ms"),
        CheckStatus.Degraded => "Slow",
        CheckStatus.Down => errorKind switch
        {
            ErrorKind.Http when statusCode is int code => string.Create(CultureInfo.InvariantCulture, $"HTTP {code}"),
            ErrorKind.Http => "HTTP error",
            ErrorKind.Content => "Expected content missing",
            ErrorKind.Timeout => "Timed out",
            ErrorKind.Dns => "DNS lookup failed",
            ErrorKind.Tcp => "Connection failed",
            ErrorKind.Tls => "TLS handshake failed",
            ErrorKind.Blocked => "Endpoint blocked",
            _ => "Failed",
        },
        CheckStatus.Paused => "Paused",
        CheckStatus.Maintenance => "In maintenance",
        _ => "Not yet checked",
    };

    // Said in one line at the top of an incident. The tense matters more than the words: a person
    // arriving from an alert needs to know within a second whether this is still happening.
    public static string IncidentHeadline(bool open, ErrorKind? errorKind) =>
        (open ? "Ongoing: " : "Ended: ") + Outcome(CheckStatus.Down, null, null, errorKind);
}
