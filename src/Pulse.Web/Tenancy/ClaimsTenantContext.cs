namespace Pulse.Web.Tenancy;

public sealed class ClaimsTenantContext(IHttpContextAccessor httpContextAccessor) : ITenantContext
{
    public Guid TenantId =>
        Guid.TryParse(httpContextAccessor.HttpContext?.User.FindFirst(TenantClaims.TenantId)?.Value, out var tenantId)
            ? tenantId
            : Guid.Empty;
}
