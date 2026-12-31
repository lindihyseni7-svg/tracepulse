using System.ComponentModel.DataAnnotations;
using System.Net;
using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Data;
using TracePulse.Api.Monitoring;

namespace TracePulse.Api.Features;

public sealed record LookInput([Required, StringLength(2000)] string Url);

/// <summary>Addresses that need no account: a single look, the report of a job, and the badge of a status page.</summary>
public static class Open
{
    public static void MapOpen(this WebApplication app, RouteGroupBuilder api)
    {
        api.MapPost("/look", async (LookInput input, OneLook look, AddressGuard guard, CancellationToken cancel) =>
        {
            var text = input.Url.Trim();
            if (!text.Contains("://")) text = $"https://{text}";
            return Addresses.IsUsable(text, guard) ? Results.Ok(await look.RunAsync(new(text), cancel)) : Problems.Field("url", "Enter a public address, like example.com");
        }).WithTags("Without an account").RequireRateLimiting("look");

        // Simple enough for "curl" at the end of a script.
        foreach (var (path, failed) in new[] { ("/beat/{token}", false), ("/beat/{token}/fail", true) })
            app.MapMethods(path, ["GET", "POST"], async (string token, CheckService checks, CancellationToken cancel) =>
                await checks.BeatAsync(token, failed, cancel) ? Results.Text("ok") : Results.NotFound()).WithTags("Without an account").RequireRateLimiting("beat");

        app.MapGet("/badge/{slug}.svg", async (string slug, HttpContext http, AppDb db, CancellationToken cancel) =>
        {
            var states = await db.StatusPages.Where(x => x.Slug == slug).Select(x => x.Monitors.Where(m => !m.IsPaused).Select(m => m.State).ToList()).FirstOrDefaultAsync(cancel);
            if (states is null) return Results.NotFound();
            var down = states.Count(x => x == MonitorState.Down);
            var (text, color) = down > 0 ? (down == states.Count ? "down" : $"{down} of {states.Count} down", "#c2311d") : states.Contains(MonitorState.Up) ? ("all up", "#0b7a55") : ("no data", "#5b6b75");
            http.Response.Headers.CacheControl = "public, max-age=60";
            var width = 14 + (text.Length * 7);
            return Results.Text($"""
                <svg xmlns="http://www.w3.org/2000/svg" width="{50 + width}" height="20" role="img" aria-label="status: {WebUtility.HtmlEncode(text)}"><clipPath id="r"><rect width="{50 + width}" height="20" rx="4"/></clipPath><g clip-path="url(#r)"><rect width="50" height="20" fill="#0c2230"/><rect x="50" width="{width}" height="20" fill="{color}"/></g><g fill="#fff" font-family="Verdana,Geneva,sans-serif" font-size="11" text-anchor="middle"><text x="25" y="14">status</text><text x="{50 + (width / 2)}" y="14">{WebUtility.HtmlEncode(text)}</text></g></svg>
                """, "image/svg+xml");
        }).WithTags("Without an account");
    }
}
