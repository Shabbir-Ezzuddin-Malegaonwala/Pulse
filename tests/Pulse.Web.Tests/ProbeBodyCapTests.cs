using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Web.Checking;
using Pulse.Web.Domain;

namespace Pulse.Web.Tests;

// A content assertion made us read whatever the target chose to send. The target is not ours, its
// size is not ours to decide, and the process that runs out of memory is monitoring every other
// customer at the time.
[Collection(nameof(PostgresCollectionDefinition))]
public sealed class ProbeBodyCapTests(PostgresFixture fixture) : IDisposable
{
    private const int _port = 5392;
    private const string _marker = "PULSE-MARKER";

    private readonly PulseApplication _application = new(fixture.ConnectionString);

    [Fact]
    [SuppressMessage("Reliability", "CA2000", Justification = "HttpListener is closed in the finally block.")]
    public async Task AMarkerBeyondTheCapIsNotReadAndOneInsideItIs()
    {
        // Two identical requests against the same enormous body. The marker inside the first 64 KB is
        // found; the one sitting a megabyte in is not, which is only possible if we stopped reading.
        // Without the cap both are found, and the whole megabyte is in memory to prove it.
        var probe = _application.Services.GetServices<ICheckProbe>().Single(p => p.CanProbe(CheckKind.Http));

        var server = new HttpListener();
        server.Prefixes.Add(FormattableString.Invariant($"http://127.0.0.1:{_port}/"));
        server.Start();

        try
        {
            var serving = Task.Run(async () =>
            {
                for (var i = 0; i < 2; i++)
                {
                    var context = await server.GetContextAsync();
                    context.Response.StatusCode = 200;

                    try
                    {
                        await WriteHugeBodyAsync(context.Response.OutputStream);
                    }
                    catch (HttpListenerException)
                    {
                        // Expected on the capped read: we hang up mid-body.
                    }
                    catch (IOException)
                    {
                        // Same, seen as a broken pipe on some runtimes.
                    }

                    context.Response.Close();
                }
            });

            var near = await probe.ProbeAsync(Check(_marker + "-NEAR"), CancellationToken.None);
            var far = await probe.ProbeAsync(Check(_marker + "-FAR"), CancellationToken.None);

            Assert.Equal(CheckStatus.Up, near.Status);
            Assert.Equal(CheckStatus.Down, far.Status);
            Assert.Equal(ErrorKind.Content, far.ErrorKind);

            await serving.WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally
        {
            server.Close();
        }
    }

    [Fact]
    [SuppressMessage("Reliability", "CA2000", Justification = "HttpListener is closed in the finally block.")]
    public async Task ASlowAnswerUnderTheTimeoutIsDegradedRatherThanDown()
    {
        // The gap between "slow" and "broken" is the whole point of a latency threshold. Answering
        // late is still answering, and calling it Down would put a working site on a status page as
        // an outage.
        var probe = _application.Services.GetServices<ICheckProbe>().Single(p => p.CanProbe(CheckKind.Http));

        var server = new HttpListener();
        server.Prefixes.Add(FormattableString.Invariant($"http://127.0.0.1:{_port + 1}/"));
        server.Start();

        try
        {
            var serving = Task.Run(async () =>
            {
                var context = await server.GetContextAsync();

                await Task.Delay(TimeSpan.FromMilliseconds(400));

                context.Response.StatusCode = 200;
                context.Response.Close();
            });

            var check = Check(expect: null);
            check.Port = _port + 1;
            check.DegradedMs = 100;
            check.TimeoutMs = 10000;

            var outcome = await probe.ProbeAsync(check, CancellationToken.None);

            await serving.WaitAsync(TimeSpan.FromSeconds(30));

            Assert.Equal(CheckStatus.Degraded, outcome.Status);
            Assert.Equal(200, outcome.StatusCode);
            Assert.Null(outcome.ErrorKind);
        }
        finally
        {
            server.Close();
        }
    }

    public void Dispose() => _application.Dispose();

    // Near marker at the very start, far marker a megabyte in, filler between.
    private static async Task WriteHugeBodyAsync(Stream output)
    {
        await output.WriteAsync(Encoding.UTF8.GetBytes(_marker + "-NEAR"));

        var filler = Encoding.UTF8.GetBytes(new string('.', 64 * 1024));

        for (var written = 0; written < 16; written++)
        {
            await output.WriteAsync(filler);
            await output.FlushAsync();
        }

        await output.WriteAsync(Encoding.UTF8.GetBytes(_marker + "-FAR"));
    }

    private static Check Check(string? expect) => new()
    {
        Id = Guid.NewGuid(),
        Kind = CheckKind.Http,
        Scheme = CheckScheme.Http,
        Host = "127.0.0.1",
        Port = _port,
        Path = "/",
        IntervalSeconds = 60,
        TimeoutMs = 20000,
        FailureThreshold = 2,
        IsEnabled = true,
        ExpectContent = expect,
    };
}
