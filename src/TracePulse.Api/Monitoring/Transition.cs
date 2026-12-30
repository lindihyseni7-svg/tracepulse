using TracePulse.Api.Data;
using Monitor = TracePulse.Api.Data.Monitor;

namespace TracePulse.Api.Monitoring;

public enum Change { None, WentDown, Recovered }

/// <summary>The rules for when a monitor counts as down. One failed check can be a coincidence, so it takes two in a row.</summary>
public static class Transition
{
    public const int FailuresUntilDown = 2;
    private static readonly TimeSpan SecondLook = TimeSpan.FromSeconds(30);

    public static Change Apply(Monitor monitor, ProbeResult result, DateTime now)
    {
        monitor.LastCheckedAt = now;
        monitor.LastResponseMs = result.IsUp ? result.ResponseMs : null;
        monitor.LastError = result.Error;
        monitor.CertificateExpiresAt = result.CertificateExpiresAt ?? monitor.CertificateExpiresAt;
        monitor.NextCheckAt = now.AddSeconds(monitor.IntervalSeconds);
        var before = monitor.State;

        if (result.IsUp)
        {
            (monitor.Failures, monitor.FailingSince, monitor.State) = (0, null, MonitorState.Up);
            return before == MonitorState.Down ? Change.Recovered : Change.None;
        }

        monitor.Failures++;
        monitor.FailingSince ??= now;
        if (monitor.Failures < FailuresUntilDown)
        {
            // Look again soon instead of waiting for the whole interval.
            if (SecondLook.TotalSeconds < monitor.IntervalSeconds) monitor.NextCheckAt = now + SecondLook;
            return Change.None;
        }
        monitor.State = MonitorState.Down;
        return before == MonitorState.Down ? Change.None : Change.WentDown;
    }
}
