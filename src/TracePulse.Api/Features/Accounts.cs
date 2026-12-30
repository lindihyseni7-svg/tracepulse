using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Alerts;
using TracePulse.Api.Data;
using TracePulse.Api.Monitoring;

namespace TracePulse.Api.Features;

public sealed record RegisterInput([Required, StringLength(80, MinimumLength = 1)] string Name, [Required, EmailAddress, StringLength(254)] string Email, [Required, StringLength(200, MinimumLength = 10)] string Password);
public sealed record LoginInput([Required, StringLength(254)] string Email, [Required, StringLength(200)] string Password);
public sealed record ForgotInput([Required, EmailAddress, StringLength(254)] string Email);
public sealed record ResetInput([Required, StringLength(2000)] string Token, [Required, StringLength(200, MinimumLength = 10)] string Password);
public sealed record ConfirmInput([Required, StringLength(2000)] string Token);
public sealed record AlertSettingsInput(bool EmailAlerts, [StringLength(2000)] string? WebhookUrl);
public sealed record DeleteAccountInput([Required, StringLength(200)] string Password);

public sealed record Me(string Name, string? Email, bool IsDemo, bool EmailConfirmed, bool EmailAlerts, string? WebhookUrl, bool CanSendEmail, int MostMonitors);

/// <summary>The id of the signed-in person. Every query on customer data is filtered by it.</summary>
public static class Principal
{
    public static Guid Id(this ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
}

public static class Accounts
{
    private const string Stamp = "stamp";
    private static readonly PasswordHasher<User> Hasher = new();
    // Checked when there is no such account, so the time of an answer does not say whether an address is registered.
    private static readonly string NoPassword = Hasher.HashPassword(null!, Guid.NewGuid().ToString());

    public static void MapAccounts(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Account").RequireRateLimiting("auth");
        auth.MapPost("/register", Register);
        auth.MapPost("/login", Login);
        auth.MapPost("/demo", StartDemo);
        auth.MapPost("/forgot", Forgot);
        auth.MapPost("/reset", Reset);
        auth.MapPost("/confirm", Confirm);

        var account = api.MapGroup("/account").WithTags("Account");
        account.MapPost("/logout", (HttpContext http) => http.SignOutAsync());
        account.MapGet("/", async (ClaimsPrincipal who, AppDb db, Mailer mailer, CancellationToken cancel) =>
            who.Identity?.IsAuthenticated == true ? Results.Ok(Describe(await db.Users.AsNoTracking().FirstAsync(x => x.Id == who.Id(), cancel), mailer)) : Results.NoContent());
        account.MapPut("/alerts", SaveAlerts).RequireAuthorization();
        account.MapPost("/alerts/test", TestWebhook).RequireAuthorization().RequireRateLimiting("auth");
        account.MapPost("/confirmation", SendConfirmation).RequireAuthorization().RequireRateLimiting("auth");
        account.MapPost("/delete", Delete).RequireAuthorization().RequireRateLimiting("auth");
    }

    public static async Task CheckSessionAsync(CookieValidatePrincipalContext context)
    {
        var db = context.HttpContext.RequestServices.GetRequiredService<AppDb>();
        var stamp = Guid.Parse(context.Principal!.FindFirstValue(Stamp)!);
        var id = context.Principal!.Id();
        if (await db.Users.AnyAsync(x => x.Id == id && x.SessionStamp == stamp)) return;
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync();
    }

    private static async Task<IResult> Register(RegisterInput input, AppDb db, HttpContext http, Mailer mailer, TimeProvider clock, CancellationToken cancel)
    {
        var user = new User { Name = input.Name.Trim(), Email = Normalize(input.Email), CreatedAt = clock.GetUtcNow().UtcDateTime };
        user.PasswordHash = Hasher.HashPassword(user, input.Password);
        db.Users.Add(user);
        try { await db.SaveChangesAsync(cancel); }
        catch (DbUpdateException problem) when (problem.IsDuplicate()) { return Results.Problem("There is already an account with this email address.", statusCode: 409); }
        await SignInAsync(http, user);
        return Results.Ok(Describe(user, mailer));
    }

    private static async Task<IResult> Login(LoginInput input, AppDb db, HttpContext http, Mailer mailer, CancellationToken cancel)
    {
        var email = Normalize(input.Email);
        var user = await db.Users.FirstOrDefaultAsync(x => x.Email == email && !x.IsDemo, cancel);
        var result = Hasher.VerifyHashedPassword(user!, user?.PasswordHash ?? NoPassword, input.Password);
        if (user is null || result == PasswordVerificationResult.Failed) return Results.Problem("The email address or the password is wrong.", statusCode: 401);
        await SignInAsync(http, user);
        return Results.Ok(Describe(user, mailer));
    }

    private static async Task<IResult> StartDemo(Demo demo, HttpContext http, Mailer mailer, CancellationToken cancel)
    {
        var user = await demo.CreateAsync(cancel);
        if (user is null) return Results.Problem("Many people are trying the demo right now. Please come back later, or create an account.", statusCode: 503);
        await SignInAsync(http, user);
        return Results.Ok(Describe(user, mailer));
    }

    /// <summary>Always gives the same answer, so nobody can find out who has an account.</summary>
    private static async Task<IResult> Forgot(ForgotInput input, AppDb db, Mailer mailer, Links links, ILogger<Mailer> log, CancellationToken cancel)
    {
        if (!mailer.IsReady) return Results.Problem("This installation can't send emails.", statusCode: 503);
        var email = Normalize(input.Email);
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Email == email && !x.IsDemo, cancel);
        // Not awaited, because the time would give the answer away.
        if (user is not null) _ = SendQuietlyAsync(mailer, user.Email, "Choose a new password", $"Hello {user.Name},\n\nopen this link within one hour to choose a new password:\n{links.Reset(user)}\n\nIf you did not ask for it, you can ignore this email.", log);
        return Results.NoContent();
    }

    private static async Task<IResult> Reset(ResetInput input, AppDb db, HttpContext http, Mailer mailer, Links links, CancellationToken cancel)
    {
        // The link holds the stamp of the session, so it works once.
        if (links.ReadReset(input.Token) is not { } link || await db.Users.FirstOrDefaultAsync(x => x.Id == link.UserId && x.SessionStamp == link.Stamp, cancel) is not { } user)
            return Results.Problem("This link does not work any more. Ask for a new one.", statusCode: 400);
        user.PasswordHash = Hasher.HashPassword(user, input.Password);
        user.SessionStamp = Guid.NewGuid();
        // Only the owner of the address could open the link.
        user.EmailConfirmed = true;
        await db.SaveChangesAsync(cancel);
        await SignInAsync(http, user);
        return Results.Ok(Describe(user, mailer));
    }

    private static async Task<IResult> Confirm(ConfirmInput input, AppDb db, Links links, CancellationToken cancel) =>
        links.ReadConfirmation(input.Token) is { } link && await db.Users.Where(x => x.Id == link.UserId && x.Email == link.Email).ExecuteUpdateAsync(x => x.SetProperty(u => u.EmailConfirmed, true), cancel) == 1
            ? Results.NoContent()
            : Results.Problem("This link does not work any more. Ask for a new one in the settings.", statusCode: 400);

    private static async Task<IResult> SendConfirmation(ClaimsPrincipal who, AppDb db, Mailer mailer, Links links, CancellationToken cancel)
    {
        var user = await db.Users.AsNoTracking().FirstAsync(x => x.Id == who.Id(), cancel);
        if (user.IsDemo || !mailer.IsReady) return Results.Problem("No email can be sent here.", statusCode: 400);
        try { await mailer.SendAsync(user.Email, "Confirm your email address", $"Hello {user.Name},\n\nopen this link to get alerts at this address:\n{links.Confirmation(user)}", cancel); }
        catch (Exception) when (!cancel.IsCancellationRequested) { return Results.Problem("The email could not be sent. Please try again later.", statusCode: 502); }
        return Results.NoContent();
    }

    private static async Task<IResult> SaveAlerts(AlertSettingsInput input, ClaimsPrincipal who, AppDb db, Mailer mailer, AddressGuard guard, CancellationToken cancel)
    {
        var user = await db.Users.FirstAsync(x => x.Id == who.Id(), cancel);
        if (user.IsDemo) return Results.Problem("The demo account sends no alerts. Create an account to use them.", statusCode: 403);
        var webhook = string.IsNullOrWhiteSpace(input.WebhookUrl) ? null : input.WebhookUrl.Trim();
        if (webhook is not null && !Addresses.IsUsable(webhook, guard)) return Problems.Field("webhookUrl", "Enter a public address that starts with https:// or http://");
        (user.EmailAlerts, user.WebhookUrl) = (input.EmailAlerts, webhook);
        await db.SaveChangesAsync(cancel);
        return Results.Ok(Describe(user, mailer));
    }

    private static async Task<IResult> TestWebhook(ClaimsPrincipal who, AppDb db, AlertSender sender, TimeProvider clock, CancellationToken cancel)
    {
        var user = await db.Users.AsNoTracking().FirstAsync(x => x.Id == who.Id(), cancel);
        if (user.IsDemo || user.WebhookUrl is null) return Results.Problem("Save an address for alerts first.", statusCode: 400);
        var now = clock.GetUtcNow().UtcDateTime;
        var example = new Alert { Incident = new() { StartedAt = now, Cause = "This is only a test", Monitor = new() { Name = "Test alert", Url = "https://example.com" } } };
        try { await sender.PostAsync(new(user.WebhookUrl), AlertText.Json(example, new(user.WebhookUrl)), cancel); }
        catch (Exception problem) when (!cancel.IsCancellationRequested)
        {
            return Results.Problem(problem is HttpRequestException { StatusCode: { } status } ? $"The address answered with status {(int)status}." : $"{HttpProbe.Explain(problem)}.", statusCode: 502);
        }
        return Results.NoContent();
    }

    private static async Task<IResult> Delete(DeleteAccountInput input, ClaimsPrincipal who, AppDb db, HttpContext http, CancellationToken cancel)
    {
        var user = await db.Users.FirstAsync(x => x.Id == who.Id(), cancel);
        if (!user.IsDemo && Hasher.VerifyHashedPassword(user, user.PasswordHash, input.Password) == PasswordVerificationResult.Failed) return Problems.Field("password", "The password is wrong.");
        await db.Users.Where(x => x.Id == user.Id).ExecuteDeleteAsync(cancel);
        await http.SignOutAsync();
        return Results.NoContent();
    }

    private static Me Describe(User user, Mailer mailer) =>
        new(user.Name, user.IsDemo ? null : user.Email, user.IsDemo, user.EmailConfirmed, user.EmailAlerts, user.WebhookUrl, mailer.IsReady, MostMonitors(user.IsDemo));

    public static int MostMonitors(bool isDemo) => isDemo ? 5 : 20;

    private static string Normalize(string email) => email.Trim().ToLowerInvariant();

    private static Task SignInAsync(HttpContext http, User user) => http.SignInAsync(
        new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, user.Id.ToString()), new(Stamp, user.SessionStamp.ToString())], CookieAuthenticationDefaults.AuthenticationScheme)),
        new AuthenticationProperties { IsPersistent = true });

    private static async Task SendQuietlyAsync(Mailer mailer, string to, string subject, string text, ILogger log)
    {
        try { await mailer.SendAsync(to, subject, text, CancellationToken.None); }
        catch (Exception problem) { log.LogWarning(problem, "An email could not be sent"); }
    }
}

/// <summary>Links in emails. They are signed and encrypted, so nothing about them has to be stored.</summary>
public sealed class Links(IDataProtectionProvider protection, IConfiguration configuration)
{
    private readonly ITimeLimitedDataProtector confirmations = protection.CreateProtector("confirm-email").ToTimeLimitedDataProtector();
    private readonly ITimeLimitedDataProtector resets = protection.CreateProtector("reset-password").ToTimeLimitedDataProtector();
    private readonly string home = (configuration["App:Url"] ?? "http://localhost:5080").TrimEnd('/');

    // Behind the #, the token never reaches the log of a server.
    public string Confirmation(User user) => $"{home}/confirm#{confirmations.Protect($"{user.Id}|{user.Email}", TimeSpan.FromDays(3))}";
    public string Reset(User user) => $"{home}/reset#{resets.Protect($"{user.Id}|{user.SessionStamp}", TimeSpan.FromHours(1))}";

    public (Guid UserId, string Email)? ReadConfirmation(string token) => Read(confirmations, token) is [var id, var email] ? (Guid.Parse(id), email) : null;
    public (Guid UserId, Guid Stamp)? ReadReset(string token) => Read(resets, token) is [var id, var stamp] ? (Guid.Parse(id), Guid.Parse(stamp)) : null;

    private static string[]? Read(ITimeLimitedDataProtector protector, string token)
    {
        try { return protector.Unprotect(token).Split('|', 2); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
    }
}
