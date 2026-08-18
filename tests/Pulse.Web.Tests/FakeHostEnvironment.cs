using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Pulse.Web.Tests;

internal sealed class FakeHostEnvironment(string contentRootPath) : IHostEnvironment
{
    public string ApplicationName { get; set; } = "Pulse.Web.Tests";
    public string EnvironmentName { get; set; } = Environments.Development;
    public string ContentRootPath { get; set; } = contentRootPath;
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
