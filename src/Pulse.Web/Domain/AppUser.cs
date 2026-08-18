using Microsoft.AspNetCore.Identity;

namespace Pulse.Web.Domain;

public sealed class AppUser : IdentityUser<Guid>
{
    public Guid TenantId { get; set; }
}
