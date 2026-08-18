namespace Pulse.Web.Management;

public interface ICheckTargetParser
{
    CheckTargetResult Parse(string url);
}
