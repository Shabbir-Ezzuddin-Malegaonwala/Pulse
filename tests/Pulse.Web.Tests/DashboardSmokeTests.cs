using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Web.Checking;
using Pulse.Web.Dashboard;
using Pulse.Web.Demo;

namespace Pulse.Web.Tests;

[Collection(nameof(PostgresCollectionDefinition))]
public sealed class DashboardSmokeTests(PostgresFixture fixture) : IDisposable
{
    private readonly PulseApplication _application = new(fixture.ConnectionString);

    [Fact]
    public async Task TheDoorwayRendersTheAnswerAndTheSitesBehindIt()
    {
        using var client = _application.CreateClient();

        var response = await client.GetAsync(new Uri("/", UriKind.Relative));
        var body = await response.Content.ReadAsStringAsync();

        using var scope = _application.Services.CreateScope();
        var expected = await scope.ServiceProvider
            .GetRequiredService<IDashboardProjection>()
            .ForTenantAsync(DemoData.TenantId, CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(expected.Availability.Headline, body, StringComparison.Ordinal);
        Assert.Contains(DemoData.Primary.Name, body, StringComparison.Ordinal);
        Assert.Contains(DemoData.Secondary.Name, body, StringComparison.Ordinal);
        Assert.Contains("Demo history before", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheRefreshFragmentRendersTheSameSectionsWithoutTheLayout()
    {
        using var client = _application.CreateClient();

        var body = await client.GetStringAsync(new Uri("/Dashboard/Fragment", UriKind.Relative));

        Assert.DoesNotContain("<html", body, StringComparison.Ordinal);
        Assert.Contains("Recent observations", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/demo/healthy")]
    [InlineData("/demo/missing-content")]
    public async Task TheDemoTargetsAnswerWithoutAuthentication(string path)
    {
        using var client = _application.CreateClient();

        var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    public void Dispose() => _application.Dispose();

    private sealed class PulseApplication : WebApplicationFactory<Program>
    {
        public PulseApplication(string connectionString)
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Development");
            Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", connectionString);
        }

        // The seeder must run, but a live scheduler would probe a port the test server never binds.
        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder.ConfigureTestServices(services =>
                services.Remove(services.First(d => d.ImplementationType == typeof(CheckSchedulerService))));
    }
}
