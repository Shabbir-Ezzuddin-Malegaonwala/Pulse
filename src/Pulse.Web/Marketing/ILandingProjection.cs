namespace Pulse.Web.Marketing;

public interface ILandingProjection
{
    Task<LandingViewModel> BuildAsync(CancellationToken cancellationToken);
}
