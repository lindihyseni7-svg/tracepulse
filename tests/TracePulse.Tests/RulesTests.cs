using System.Net;
using System.Text.Json;
using TracePulse.Api.Alerts;
using TracePulse.Api.Data;
using TracePulse.Api.Monitoring;
using Monitor = TracePulse.Api.Data.Monitor;

namespace TracePulse.Tests;

public class RulesTests
{
    private static readonly DateTime Start = new(2027, 1, 4, 8, 0, 0, DateTimeKind.Utc);
    private static readonly ProbeResult Good = new(true, 200, 80, null);
    private static readonly ProbeResult Bad = new(false, 503, 40, "Answered with status 503");
    private static Monitor New(int interval = 300) => new() { Name = "Shop", Url = "https://shop.example", IntervalSeconds = interval };

    [Fact]
    public void One_failure_is_looked_at_again_soon_and_is_not_an_incident()
    {
        var monitor = New();
        Assert.Equal(Change.None, Transition.Apply(monitor, Bad, Start));
        Assert.Equal(MonitorState.Pending, monitor.State);
        Assert.Equal(Start.AddSeconds(30), monitor.NextCheckAt);

        Assert.Equal(Change.None, Transition.Apply(monitor, Good, Start.AddSeconds(30)));
        Assert.Equal((MonitorState.Up, 0, null), (monitor.State, monitor.Failures, monitor.FailingSince));
    }

    [Fact]
    public void Two_failures_in_a_row_are_an_incident_that_is_reported_once()
    {
        var monitor = New();
        Transition.Apply(monitor, Bad, Start);
        Assert.Equal(Change.WentDown, Transition.Apply(monitor, Bad, Start.AddSeconds(30)));
        Assert.Equal(Start, monitor.FailingSince);
        Assert.Equal(Start.AddSeconds(330), monitor.NextCheckAt);
        Assert.Equal(Change.None, Transition.Apply(monitor, Bad, Start.AddSeconds(330)));
        Assert.Equal(Change.Recovered, Transition.Apply(monitor, Good, Start.AddSeconds(630)));
        Assert.Equal(Change.None, Transition.Apply(monitor, Good, Start.AddSeconds(930)));
    }

    [Theory]
    [InlineData(null, 200, true)]
    [InlineData(null, 302, true)]
    [InlineData(null, 404, false)]
    [InlineData(401, 401, true)]
    [InlineData(401, 200, false)]
    public void The_status_has_to_be_the_expected_one(int? expected, int status, bool isRight)
    {
        var monitor = New();
        monitor.ExpectedStatus = expected;
        Assert.Equal(isRight, HttpProbe.IsExpected(monitor, status));
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("172.20.0.5")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")] // The settings of cloud servers.
    [InlineData("100.64.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("::1")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("fd00::1")]
    [InlineData("fe80::1")]
    [InlineData("64:ff9b::a00:1")]
    public void Private_addresses_are_refused(string address) => Assert.False(AddressGuard.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("172.32.0.1")]
    [InlineData("::ffff:8.8.8.8")]
    [InlineData("2606:4700:4700::1111")]
    public void Public_addresses_are_allowed(string address) => Assert.True(AddressGuard.IsPublic(IPAddress.Parse(address)));

    [Fact]
    public void An_alert_has_the_form_of_the_place_it_goes_to()
    {
        var alert = new Alert { Incident = new() { StartedAt = Start, Cause = "Status 503", Monitor = new() { Name = "Shop <1>", Url = "https://shop.example" } } };
        Assert.StartsWith("Shop <1> is down.", Read("https://discord.com/api/webhooks/1/x").GetProperty("content").GetString());
        Assert.StartsWith("Shop &lt;1&gt; is down.", Read("https://hooks.slack.com/services/x").GetProperty("text").GetString());
        Assert.Equal("monitor.down", Read("https://example.com/hook").GetProperty("event").GetString());

        JsonElement Read(string target) => JsonDocument.Parse(AlertText.Json(alert, new(target))).RootElement;
    }

    [Theory]
    [InlineData(20, "less than a minute")]
    [InlineData(750, "12 min")]
    [InlineData(7500, "2 h 5 min")]
    [InlineData(180000, "2 d 2 h")]
    public void Durations_are_easy_to_read(int seconds, string text) => Assert.Equal(text, AlertText.Duration(TimeSpan.FromSeconds(seconds)));
}
