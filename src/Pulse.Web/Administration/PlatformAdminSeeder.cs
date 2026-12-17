using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Pulse.Web.Domain;

namespace Pulse.Web.Administration;

// The only place the platform-administrator role is granted. It reads one configured address at
// start-up and grants the role to that account if it exists.
//
// Nothing a request can reach grants this role. That is the whole safety property: the portal sees
// every account, so the way in must not be something a visitor can talk to. If the address is not
// configured, no administrator exists - which is the right default for a deployment nobody has set up
// yet, rather than a door left open with a guessable key behind it.
public sealed partial class PlatformAdminSeeder(
    IServiceProvider services,
    IOptions<PlatformAdminOptions> options,
    ILogger<PlatformAdminSeeder> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.IsConfigured)
        {
            LogNoAdministrator(logger);

            return;
        }

        using var scope = services.CreateScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

        if (!await roles.RoleExistsAsync(PlatformAdmin.Role))
        {
            await roles.CreateAsync(new IdentityRole<Guid>(PlatformAdmin.Role));
        }

        var user = await users.FindByEmailAsync(options.Value.Email);

        if (user is null)
        {
            // Said out loud rather than swallowed: an administrator who has been configured but has
            // not yet signed up would otherwise find the portal simply missing, with no explanation.
            LogAdministratorNotFound(logger, options.Value.Email);

            return;
        }

        if (!await users.IsInRoleAsync(user, PlatformAdmin.Role))
        {
            await users.AddToRoleAsync(user, PlatformAdmin.Role);
        }

        LogAdministrator(logger, options.Value.Email);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "No platform administrator is configured; /admin is unreachable.")]
    private static partial void LogNoAdministrator(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Platform administrator {Email} is configured but has no account yet.")]
    private static partial void LogAdministratorNotFound(ILogger logger, string email);

    [LoggerMessage(Level = LogLevel.Information, Message = "Platform administrator is {Email}.")]
    private static partial void LogAdministrator(ILogger logger, string email);
}
