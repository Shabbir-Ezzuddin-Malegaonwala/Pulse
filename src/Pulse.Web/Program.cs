using System.Net.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Pulse.Web.Administration;
using Pulse.Web.Checking;
using Pulse.Web.Dashboard;
using Pulse.Web.Data;
using Pulse.Web.Demo;
using Pulse.Web.Domain;
using Pulse.Web.Incidents;
using Pulse.Web.Management;
using Pulse.Web.Marketing;
using Pulse.Web.Notifications;
using Pulse.Web.Probing;
using Pulse.Web.Security;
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
builder.Services.AddDefaultIdentity<AppUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = false;

        // Read from one place, so the sentence shown to the user and the rule enforced on them
        // cannot drift apart again.
        options.Password.RequiredLength = PasswordRules.MinimumLength;
        options.Password.RequireDigit = PasswordRules.RequiresDigit;
        options.Password.RequireUppercase = PasswordRules.RequiresUppercase;
        options.Password.RequireLowercase = PasswordRules.RequiresLowercase;
        options.Password.RequireNonAlphanumeric = PasswordRules.RequiresNonAlphanumeric;
        options.Password.RequiredUniqueChars = 1;

        // Stated rather than inherited, because these are the numbers that decide how long a stranger
        // can keep somebody out of their own account. Locking on five failures is what makes guessing
        // useless; keeping the lock short is what stops the lock itself being the attack, since anyone
        // who knows an email address can fail five times on purpose. Five minutes is a nuisance to the
        // owner and no help at all to a guesser, who is limited to five attempts a quarter-hour by the
        // rate limiter regardless.
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
        options.Lockout.AllowedForNewUsers = true;
    })
    .AddRoles<IdentityRole<Guid>>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddClaimsPrincipalFactory<TenantUserClaimsPrincipalFactory>();

// SPEC-01 D-13, which was written and never built: the cookie carried the framework's own name,
// which advertises the stack, and its Secure flag was SameAsRequest. Behind a proxy that terminates
// TLS and forwards plain HTTP, Request.IsHttps is false, so the session cookie shipped without Secure
// and any later plain-HTTP request to the host would hand it to anybody watching the network.
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "pulse.auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
    options.SlidingExpiration = true;
    options.ExpireTimeSpan = TimeSpan.FromDays(14);
    options.LoginPath = "/Identity/Account/Login";
    options.LogoutPath = "/Identity/Account/Logout";
    options.AccessDeniedPath = "/Identity/Account/AccessDenied";
});

// So that IsHttps and the client address are the ones the proxy saw, not the ones on the hop between
// the proxy and us. Without this the HTTPS redirect and the per-IP rate limits both read the wrong
// value - every request appearing to come from the proxy's own address.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

    // Cleared deliberately: the defaults trust only loopback, and a reverse proxy is rarely on
    // loopback. This is safe only because nothing but the proxy can reach the application - which is
    // a deployment requirement, recorded here so it is not discovered later.
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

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
        // A pooled connection skips DNS, the TCP handshake and the TLS handshake, so a probe riding one
        // reports "up" for a site whose name no longer resolves and never re-runs the address allow-list.
        // Both the measurement and the guarantee require a fresh connection every time.
        PooledConnectionLifetime = TimeSpan.Zero,
        ConnectCallback = services.GetRequiredService<ProbeHttpClient>().ConnectAsync,
        SslOptions = new SslClientAuthenticationOptions
        {
            RemoteCertificateValidationCallback = services.GetRequiredService<ProbeTlsCapture>().Validate,
        },
    });

builder.Services.Configure<EmailOptions>(builder.Configuration.GetSection(EmailOptions.Section));
builder.Services.Configure<ContactOptions>(builder.Configuration.GetSection(ContactOptions.Section));
builder.Services.Configure<PlatformAdminOptions>(builder.Configuration.GetSection(PlatformAdminOptions.Section));

// Chosen once, here, so a reviewer never has to work out which sender a given run used.
//
// The file sender writes whole message bodies to disk, and those bodies contain single-use password
// reset tokens. That is acceptable on a developer's machine and nowhere else: outside Development it
// would leave live account-takeover tokens on disk indefinitely, and the victim would never receive
// the mail, so they would request more. Refusing to start is the correct response to a deployment
// with no mail server, because starting would silently mean no alerts and a folder full of tokens.
if (string.IsNullOrWhiteSpace(builder.Configuration["Email:Host"]))
{
    if (!builder.Environment.IsDevelopment())
    {
        throw new InvalidOperationException(
            "Email:Host is not configured. Outside Development the file-based sender is refused, " +
            "because it writes password reset tokens to disk in plain text.");
    }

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

builder.Services.AddScoped<IIncidentBoard, IncidentBoard>();
builder.Services.AddScoped<IPlatformService, PlatformService>();
builder.Services.AddHostedService<PlatformAdminSeeder>();
builder.Services.AddHostedService<CheckSchedulerService>();
builder.Services.AddHostedService<RetentionService>();

// Authorisation is denied unless a route says otherwise. An endpoint added without an [Authorize]
// attribute is a mistake nobody can see by reading it; this makes that mistake a locked door rather
// than an open one. Every anonymous route in the product carries [AllowAnonymous] explicitly.
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
    .AddPolicy(PlatformAdmin.Policy, policy => policy.RequireRole(PlatformAdmin.Role));

builder.Services.AddPulseRateLimiting();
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

// First, so that every response carries them - including the ones produced by the error handler and
// by static files, which are exactly the ones a later registration would miss.
// First of all, so everything after it sees the scheme and address the client actually used.
app.UseForwardedHeaders();

app.UseSecurityHeaders();

// Before routing, so the framework's unreviewed Identity pages never get an endpoint at all.
app.UseIdentitySurface();

// Without this a 404 returns an empty body, which is what made every mistyped address render as a
// blank white page. Re-execution preserves the status code and renders a page inside it.
app.UseStatusCodePagesWithReExecute("/error/{0}");

app.UseRouting();

app.UseAuthentication();

// After authentication, so an authenticated caller is counted against their own account rather than
// against the address they share with every other user in their office.
app.UseRateLimiter();
app.UseAuthorization();

// Anonymous, explicitly. The fallback policy denies anything that does not say otherwise, and static
// assets say nothing - so every stylesheet and script was being redirected to the sign-in page and the
// whole site rendered unstyled to signed-out visitors. Every test still passed, because a test client
// asks for pages and never asks for the CSS.
app.MapStaticAssets().AllowAnonymous();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.MapRazorPages()
   .WithStaticAssets();

// An address that matches nothing has no endpoint, and the fallback authorisation policy applies to
// endpoint-less requests too - so without this, every mistyped URL asked the visitor to sign in
// before telling them it did not exist. A missing page is not a secret.
app.MapFallback(context =>
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;

        return Task.CompletedTask;
    })
    .AllowAnonymous();

app.Run();

public partial class Program
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Alerts are delivered by {Sender}.")]
    private static partial void LogEmailSender(ILogger logger, string sender);
}
