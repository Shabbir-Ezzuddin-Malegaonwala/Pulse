using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using Pulse.Web.Domain;
using Pulse.Web.Probing;

namespace Pulse.Web.Checking;

public sealed class HttpCheckProbe(
    IHttpClientFactory httpClientFactory,
    ProbeTlsCapture tlsCapture,
    TimeProvider timeProvider) : ICheckProbe
{
    // A content assertion is a substring test, and no honest one needs more than this. Reading the
    // whole body instead let a target decide how much memory we spend: a response declaring two
    // gigabytes becomes roughly four as a UTF-16 string, and the process that dies takes every
    // tenant's monitoring down with it. The cost of the cap is that a marker sitting past 64 KB reads
    // as missing, which is stated on the form rather than discovered.
    private const int _readAtMost = 64 * 1024;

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
                : await ReadCappedAsync(response.Content, attempt.Token);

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

    private static async Task<string> ReadCappedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        var stream = await content.ReadAsStreamAsync(cancellationToken);

        await using (stream.ConfigureAwait(false))
        {
            var buffer = new byte[_readAtMost];
            var filled = 0;

            while (filled < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(filled), cancellationToken);

                if (read == 0)
                {
                    break;
                }

                filled += read;
            }

            // The connection is dropped with the response still arriving when a body runs past the
            // cap. That is the point: we stop reading rather than politely draining gigabytes.
            return Encoding.UTF8.GetString(buffer, 0, filled);
        }
    }
}
