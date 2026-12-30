using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TracePulse.Api.Monitoring;
using Monitor = TracePulse.Api.Data.Monitor;

namespace TracePulse.Tests;

/// <summary>Real requests to a small server on this computer.</summary>
public sealed class ProbeTests : IAsyncLifetime
{
    private readonly WebApplication server;
    private string Address => server.Urls.First();

    public ProbeTests()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        server = builder.Build();
        server.Urls.Add("http://127.0.0.1:0");
        server.MapGet("/good", () => "All systems work");
        server.MapGet("/broken", () => Results.StatusCode(500));
        server.MapGet("/moved", () => Results.Redirect("/good"));
        server.MapGet("/slow", async (CancellationToken cancel) => { await Task.Delay(10_000, cancel); return ""; });
    }

    public Task InitializeAsync() => server.StartAsync();
    public async Task DisposeAsync() => await server.DisposeAsync();

    private static HttpProbe Probe(bool allowPrivate = true) =>
        new(new AddressGuard(new ConfigurationBuilder().AddInMemoryCollection([new("Monitoring:AllowPrivateAddresses", allowPrivate.ToString())]).Build()));

    private Task<ProbeResult> RunAsync(string path, string? keyword = null, HttpProbe? probe = null, int seconds = 10) =>
        (probe ?? Probe()).RunAsync(new Monitor { Name = "Test", Url = path.StartsWith("http") ? path : Address + path, TimeoutSeconds = seconds, Keyword = keyword }, default);

    [Fact]
    public async Task A_good_answer_is_up()
    {
        var result = await RunAsync("/good", "systems WORK");
        Assert.Equal((true, 200, null), (result.IsUp, result.StatusCode, result.Error));
    }

    [Fact]
    public async Task A_redirect_is_followed() => Assert.Equal(200, (await RunAsync("/moved")).StatusCode);

    [Fact]
    public async Task A_wrong_status_is_down() => Assert.Equal("Answered with status 500", (await RunAsync("/broken")).Error);

    [Fact]
    public async Task A_missing_text_is_down() => Assert.Equal("The answer does not contain \"Welcome\"", (await RunAsync("/good", "Welcome")).Error);

    [Fact]
    public async Task No_answer_in_time_is_down() => Assert.Equal("No answer within 1 seconds", (await RunAsync("/slow", seconds: 1)).Error);

    [Fact]
    public async Task A_closed_port_is_down() => Assert.Equal("The server refused the connection", (await RunAsync("http://127.0.0.1:9")).Error);

    [Fact]
    public async Task A_private_address_is_never_called()
    {
        Assert.Equal(AddressGuard.Refused, (await RunAsync("/good", probe: Probe(allowPrivate: false))).Error);
        // The name looks harmless, and only the connection shows where it leads.
        Assert.Equal(AddressGuard.Refused, (await RunAsync(Address.Replace("127.0.0.1", "localhost") + "/good", probe: Probe(allowPrivate: false))).Error);
    }
}
