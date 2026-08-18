namespace Pulse.Web.Notifications;

public sealed class EmailOptions
{
    public const string Section = "Email";

    public string? Host { get; set; }
    public int Port { get; set; } = 25;
    public string? User { get; set; }
    public string? Password { get; set; }
    public bool EnableSsl { get; set; }
    public string FromAddress { get; set; } = "pulse@localhost";
    public string Directory { get; set; } = "App_Data/sent-mail";
    public string BaseUrl { get; set; } = "http://localhost:5080";
}
