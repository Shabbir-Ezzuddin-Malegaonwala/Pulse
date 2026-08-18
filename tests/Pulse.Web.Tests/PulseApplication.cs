using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Pulse.Web.Checking;

namespace Pulse.Web.Tests;

public sealed class PulseApplication : WebApplicationFactory<Program>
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
