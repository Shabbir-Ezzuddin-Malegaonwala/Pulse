using System.Net.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Pulse.Web.Checking;
using Pulse.Web.Dashboard;
using Pulse.Web.Data;
using Pulse.Web.Demo;
using Pulse.Web.Domain;
using Pulse.Web.Management;
using Pulse.Web.Marketing;
using Pulse.Web.Notifications;
using Pulse.Web.Probing;
using Pulse.Web.Status;
using Pulse.Web.Tenancy;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
// Not pooled: the tenant query filter reads instance state, and pooling would reuse a context with another tenant's id.
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseNpgsql(connectionString));
builder.Services.AddDatabaseDeveloperPageExceptionFilter();

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITenantContext, ClaimsTenantContext>();

// Email confirmation returns once a mail sender is configured; until then it would lock every new account out.
builder.Services.AddDefaultIdentity<AppUser>(options => options.SignIn.RequireConfirmedAccount = false)
    .AddRoles<IdentityRole<Guid>>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddClaimsPrincipalFactory<TenantUserClaimsPrincipalFactory>();

builder.Services.AddSingleton<IDnsResolver, SystemDnsResolver>();
builder.Services.AddSingleton<IEndpointValidator>(services =>
    new EndpointValidator(services.GetRequiredService<IDnsResolver>(), allowLoopback: builder.Environment.IsDevelopment()));
builder.Services.AddSingleton<ProbeHttpClient>();
builder.Services.AddSingleton<ProbeTlsCapture>();
builder.Services.AddHttpClient(ProbeHttpClient.Name)
    .ConfigurePrimaryHttpMessageHandler(services => new SocketsHttpHandler
    {
        // A redirect to an internal address would bypass validation, so a redirect is reported as its status code.
        AllowAutoRedirect = false,
        ConnectCallback = services.GetRequiredService<ProbeHttpClient>().ConnectAsync,
        SslOptions = new SslClientAuthenticationOptions
        {
            RemoteCertificateValidationCallback = services.GetRequiredService<ProbeTlsCapture>().Validate,
        },
    });

builder.Services.Configure<EmailOptions>(builder.Configuration.GetSection(EmailOptions.Section));

// Chosen once, here, so a reviewer never has to work out which sender a given run used.
if (string.IsNullOrWhiteSpace(builder.Configuration["Email:Host"]))
{
    builder.Services.AddSingleton<IEmailSender, FileEmailSender>();
}
else
{
    builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
}

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ICheckProbe, HttpCheckProbe>();
builder.Services.AddSingleton<ICheckProbe, TcpCheckProbe>();
builder.Services.AddSingleton<ICheckStateMachine, CheckStateMachine>();
builder.Services.AddSingleton<INextRunCalculator, NextRunCalculator>();
builder.Services.AddScoped<IObservationRecorder, ObservationRecorder>();
builder.Services.AddScoped<IIncidentService, IncidentService>();
builder.Services.AddScoped<INotificationService, EmailNotificationService>();
builder.Services.AddScoped<ICheckRunner, CheckRunner>();
builder.Services.AddScoped<IDueCheckProvider, DueCheckProvider>();
builder.Services.AddSingleton<MonitoringHeartbeat>();
builder.Services.AddScoped<IDashboardProjection, DashboardProjection>();
builder.Services.AddScoped<IStatusPageProjection, StatusPageProjection>();
builder.Services.AddScoped<ILandingProjection, LandingProjection>();
builder.Services.AddSingleton<ICheckTargetParser, CheckTargetParser>();
builder.Services.AddScoped<ISiteService, SiteService>();
builder.Services.AddScoped<ICheckService, CheckService>();

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddHostedService<DemoSeeder>();
}

builder.Services.AddHostedService<CheckSchedulerService>();

builder.Services.AddControllersWithViews();

var app = builder.Build();

LogEmailSender(app.Logger, app.Services.GetRequiredService<IEmailSender>().GetType().Name);

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();
}
else
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
    // Development probes the application's own http endpoint, which a redirect to https would break.
    app.UseHttpsRedirection();
}

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.MapRazorPages()
   .WithStaticAssets();

app.Run();

public partial class Program
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Alerts are delivered by {Sender}.")]
    private static partial void LogEmailSender(ILogger logger, string sender);
}
