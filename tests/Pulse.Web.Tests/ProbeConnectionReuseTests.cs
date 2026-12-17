using System.Diagnostics.CodeAnalysis;
using System.Net;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Web.Probing;

namespace Pulse.Web.Tests;

// The address allow-list runs inside SocketsHttpHandler.ConnectCallback, which fires when a connection
// is opened rather than when a request is sent. On a pooled connection it would not fire at all, so a
// probe would report "up" without re-resolving the host or re-checking the address. This drives the
// real client the application registers and counts how many times it resolved.
[Collection(nameof(PostgresCollectionDefinition))]
public sealed class ProbeConnectionReuseTests(PostgresFixture fixture) : IDisposable
{
    private readonly PulseApplication _application = new(fixture.ConnectionString);

    [Fact]
    [SuppressMessage("Reliability", "CA2000", Justification = "HttpListener is closed in the finally block.")]
    public async Task EveryProbeReResolvesTheHostRatherThanReusingAConnection()
    {
        var resolver = new CountingResolver();
        using var application = _application.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<IDnsResolver>(resolver)));

        var server = new HttpListener();
        server.Prefixes.Add("http://127.0.0.1:5391/");
        server.Start();

        try
        {
            var serving = Task.Run(async () =>
            {
                for (var i = 0; i < 2; i++)
                {
                    var context = await server.GetContextAsync();
                    context.Response.StatusCode = 200;
                    context.Response.Close();
                }
            });

            var probes = application.Services.GetRequiredService<IHttpClientFactory>();
            using var client = probes.CreateClient(ProbeHttpClient.Name);
            var target = new Uri("http://127.0.0.1:5391/");

            (await client.GetAsync(target)).Dispose();
            (await client.GetAsync(target)).Dispose();

            await serving;

            Assert.Equal(2, resolver.Calls);
        }
        finally
        {
            server.Close();
        }
    }

    public void Dispose() => _application.Dispose();

    private sealed class CountingResolver : IDnsResolver
    {
        private int _calls;

        public int Calls => _calls;

        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);

            return Task.FromResult(new[] { IPAddress.Loopback });
        }
    }
}
