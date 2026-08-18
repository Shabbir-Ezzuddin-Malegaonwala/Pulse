namespace Pulse.Web.Domain;

public sealed class Site : ITenantScoped
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public required string Name { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public ICollection<Check> Checks { get; } = [];
}
