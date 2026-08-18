using System.Net.Sockets;
using System.Security.Authentication;
using Pulse.Web.Domain;
using Pulse.Web.Probing;

namespace Pulse.Web.Checking;

public sealed class HttpCheckProbe(
    IHttpClientFactory httpClientFactory,
    ProbeTlsCapture tlsCapture,
    TimeProvider timeProvider) : ICheckProbe
{
    public bool CanProbe(CheckKind kind) => kind == CheckKind.Http;

    public async Task<ProbeOutcome> ProbeAsync(Check check, CancellationToken cancellationToken)
    {
        var uri = new UriBuilder(
            check.Scheme == CheckScheme.Https ? Uri.UriSchemeHttps : Uri.UriSchemeHttp,
            check.Host,
            check.Port ?? -1,
            check.Path ?? "/").Uri;

        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        attempt.CancelAfter(check.TimeoutMs);

        var started = timeProvider.GetTimestamp();

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await httpClientFactory.CreateClient(ProbeHttpClient.Name)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, attempt.Token);

            var body = check.ExpectContent is null && check.ForbidContent is null
                ? string.Empty
                : await response.Content.ReadAsStringAsync(attempt.Token);

            var elapsedMs = (int)timeProvider.GetElapsedTime(started).TotalMilliseconds;
            var statusCode = (int)response.StatusCode;
            var tlsExpiresAt = check.Scheme == CheckScheme.Https ? tlsCapture.ExpiryFor(check.Host) : null;

            if (!response.IsSuccessStatusCode)
            {
                return new ProbeOutcome(CheckStatus.Down, elapsedMs, statusCode, ErrorKind.Http, response.StatusCode.ToString(), tlsExpiresAt);
            }

            if (check.ExpectContent is not null && !body.Contains(check.ExpectContent, StringComparison.Ordinal))
            {
                return new ProbeOutcome(CheckStatus.Down, elapsedMs, statusCode, ErrorKind.Content, "Expected content is missing.", tlsExpiresAt);
            }

            if (check.ForbidContent is not null && body.Contains(check.ForbidContent, StringComparison.Ordinal))
            {
                return new ProbeOutcome(CheckStatus.Down, elapsedMs, statusCode, ErrorKind.Content, "Forbidden content is present.", tlsExpiresAt);
            }

            var status = check.DegradedMs is int degradedMs && elapsedMs > degradedMs ? CheckStatus.Degraded : CheckStatus.Up;

            return new ProbeOutcome(status, elapsedMs, statusCode, null, null, tlsExpiresAt);
        }
        // Our timeout and application shutdown both cancel; only ours is an outage worth recording.
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ProbeOutcome(CheckStatus.Down, null, null, ErrorKind.Timeout, "The request exceeded the configured timeout.", null);
        }
        catch (HttpRequestException ex)
        {
            var (kind, detail) = ex.InnerException switch
            {
                EndpointBlockedException blocked => (ErrorKind.Blocked, blocked.Message),
                SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain } dns => (ErrorKind.Dns, dns.Message),
                SocketException socket => (ErrorKind.Tcp, socket.Message),
                AuthenticationException tls => (ErrorKind.Tls, tls.Message),
                _ => (ErrorKind.Tcp, ex.Message),
            };

            return new ProbeOutcome(CheckStatus.Down, null, null, kind, detail, null);
        }
    }
}
