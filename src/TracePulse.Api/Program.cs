using System.Net;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Alerts;
using TracePulse.Api.ApiTests;
using TracePulse.Api.Data;
using TracePulse.Api.Features;
using TracePulse.Api.Monitoring;
using TracePulse.Api.Telemetry;

var builder = WebApplication.CreateBuilder(args);
var services = builder.Services;

services.AddDbContext<AppDb>((provider, options) => options.UseNpgsql(DatabaseAddress.Read(provider.GetRequiredService<IConfiguration>().GetConnectionString("Database"))).UseSnakeCaseNamingConvention());
services.AddDataProtection().SetApplicationName("TracePulse").PersistKeysToDbContext<AppDb>();
services.AddSingleton(TimeProvider.System);
services.AddSingleton<AddressGuard>();
services.AddSingleton<HttpProbe>();
services.AddSingleton<DnsProbe>();
services.AddSingleton<CertificateProbe>();
services.AddSingleton<OneLook>();
services.AddSingleton<CollectionBox>();
services.AddSingleton<IProbe, Probe>();
services.AddSingleton<Mailer>();
services.AddSingleton<Links>();
services.AddScoped<CheckService>();
services.AddScoped<IncidentDesk>();
services.AddScoped<TelemetryStore>();
services.AddScoped<ServiceWatch>();
services.AddScoped<ApiRunner>();
services.AddScoped<AlertSender>();
services.AddScoped<Demo>();
if (builder.Configuration.GetValue("Monitoring:Enabled", true))
{
    services.AddHostedService<CheckWorker>();
    services.AddHostedService<WatchWorker>();
    services.AddHostedService<AlertWorker>();
    services.AddHostedService<CleanupWorker>();
}

services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = "tracepulse";
    // Other websites can't send this cookie, so they can't act in the name of somebody.
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = builder.Environment.IsProduction() && builder.Configuration["App:Url"]?.StartsWith("https") == true ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromDays(14);
    options.Events.OnRedirectToLogin = context => { context.Response.StatusCode = 401; return Task.CompletedTask; };
    options.Events.OnRedirectToAccessDenied = context => { context.Response.StatusCode = 403; return Task.CompletedTask; };
    options.Events.OnValidatePrincipal = Accounts.CheckSessionAsync;
});
services.AddAuthorizationBuilder().AddPolicy("owner", policy => policy.RequireRole(nameof(Role.Owner)));
services.AddRequestDecompression();
services.AddValidation();
services.AddProblemDetails();
services.AddOpenApi();
services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.OnRejected = async (context, cancel) => await Results.Problem("Too many requests. Please wait a minute.", statusCode: 429).ExecuteAsync(context.HttpContext);
    var perMinute = builder.Configuration.GetValue("RateLimit:AuthPerMinute", 20);
    PerMinute("auth", perMinute);
    PerMinute("look", builder.Configuration.GetValue("RateLimit:LookPerMinute", 6));
    PerMinute("beat", 120);
    PerMinute("intake", builder.Configuration.GetValue("RateLimit:IntakePerMinute", 240));
    options.AddPolicy("run", http => RateLimitPartition.GetFixedWindowLimiter(http.User.FindFirst("team")?.Value ?? "", _ => new() { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
    void PerMinute(string name, int most) =>
        options.AddPolicy(name, http => RateLimitPartition.GetFixedWindowLimiter(http.Connection.RemoteIpAddress ?? IPAddress.None, _ => new() { PermitLimit = most, Window = TimeSpan.FromMinutes(1) }));
});
services.Configure<ForwardedHeadersOptions>(options =>
{
    // The app stands behind one proxy, which adds the address of the visitor at the end.
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();

if (builder.Configuration.GetValue("Database:MigrateOnStart", true))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<AppDb>().Database.MigrateAsync();
}

if (app.Configuration.GetValue<bool>("App:BehindProxy")) app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.Use((context, next) =>
{
    var headers = context.Response.Headers;
    headers.XContentTypeOptions = "nosniff";
    headers.XFrameOptions = "DENY";
    headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    headers.ContentSecurityPolicy = "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    return next();
});
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    // The names of built files change with their content, so they can be kept for good.
    OnPrepareResponse = file => file.Context.Response.Headers.CacheControl = file.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache",
});
app.UseRequestDecompression();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapGet("/health", async (AppDb db, CancellationToken cancel) => await db.Database.CanConnectAsync(cancel) ? Results.Ok(new { status = "ok" }) : Results.StatusCode(503)).ExcludeFromDescription();
app.MapOpenApi();
var api = app.MapGroup("/api");
api.MapAccounts();
api.MapPublicStatus();
app.MapOpen(api);
app.MapIntake();
// Everything here belongs to a team. Viewers can read, and only the others can change something.
var inside = api.MapGroup("").RequireAuthorization().AddEndpointFilter(async (context, next) =>
    !HttpMethods.IsGet(context.HttpContext.Request.Method) && context.HttpContext.User.IsInRole(nameof(Role.Viewer)) ? Results.Problem("You can look at everything, but not change it.", statusCode: 403) : await next(context));
inside.MapMonitors();
inside.MapIncidents();
inside.MapServices();
inside.MapTraces();
inside.MapGoals();
inside.MapCollections();
inside.MapStatusPages();
inside.MapTeams();
inside.MapDemo();
api.MapFallback(() => Results.NotFound()).ExcludeFromDescription();
// Every other address belongs to the web app.
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
