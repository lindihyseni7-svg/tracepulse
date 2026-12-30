namespace TracePulse.Api.Data;

public enum MonitorState { Pending, Up, Down }

public sealed class User
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public required string Email { get; set; }
    public required string Name { get; set; }
    public string PasswordHash { get; set; } = "";
    /// <summary>Changes with the password, which ends all other sessions.</summary>
    public Guid SessionStamp { get; set; } = Guid.NewGuid();
    /// <summary>Alerts are only sent to an address whose owner has opened the link.</summary>
    public bool EmailConfirmed { get; set; }
    public bool EmailAlerts { get; set; }
    public string? WebhookUrl { get; set; }
    /// <summary>A temporary account with example history. It is deleted after a day.</summary>
    public bool IsDemo { get; init; }
    public DateTime CreatedAt { get; init; }
    public List<Monitor> Monitors { get; } = [];
}

public sealed class Monitor
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid UserId { get; init; }
    public User? User { get; init; }
    public required string Name { get; set; }
    public required string Url { get; set; }
    public string Method { get; set; } = "GET";
    public int IntervalSeconds { get; set; } = 300;
    public int TimeoutSeconds { get; set; } = 10;
    /// <summary>Null accepts every status from 200 to 399.</summary>
    public int? ExpectedStatus { get; set; }
    /// <summary>A text that has to be in the answer.</summary>
    public string? Keyword { get; set; }
    public bool IsPaused { get; set; }
    public DateTime CreatedAt { get; init; }

    public MonitorState State { get; set; } = MonitorState.Pending;
    public DateTime NextCheckAt { get; set; }
    public DateTime? LastCheckedAt { get; set; }
    public int? LastResponseMs { get; set; }
    public string? LastError { get; set; }
    public DateTime? CertificateExpiresAt { get; set; }
    /// <summary>Failed checks in a row, and when the first of them was.</summary>
    public int Failures { get; set; }
    public DateTime? FailingSince { get; set; }

    public List<Incident> Incidents { get; } = [];
}

public sealed class CheckResult
{
    public long Id { get; init; }
    public Guid MonitorId { get; init; }
    public Monitor? Monitor { get; init; }
    public DateTime CheckedAt { get; init; }
    public bool IsUp { get; init; }
    public int? StatusCode { get; init; }
    public int ResponseMs { get; init; }
    public string? Error { get; init; }
}

/// <summary>One row for each day. It stays after the single checks are deleted.</summary>
public sealed class DailyStat
{
    public Guid MonitorId { get; init; }
    public Monitor? Monitor { get; init; }
    public DateOnly Day { get; init; }
    public int Checks { get; init; }
    public int Failed { get; init; }
}

public sealed class Incident
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid MonitorId { get; init; }
    public Monitor? Monitor { get; init; }
    public DateTime StartedAt { get; init; }
    public DateTime? ResolvedAt { get; set; }
    public required string Cause { get; init; }
}

public enum AlertChannel { Email, Webhook }

/// <summary>A message that is saved together with the incident and sent afterwards, so a crash can't lose it.</summary>
public sealed class Alert
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid IncidentId { get; init; }
    public Incident? Incident { get; init; }
    public AlertChannel Channel { get; init; }
    /// <summary>False when the monitor went down, true when it works again.</summary>
    public bool Recovered { get; init; }
    public int Attempts { get; set; }
    public DateTime? NextAttemptAt { get; set; }
    public DateTime? SentAt { get; set; }
    public string? LastError { get; set; }
}

public sealed class StatusPage
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid UserId { get; init; }
    public User? User { get; init; }
    public required string Slug { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedAt { get; init; }
    public List<Monitor> Monitors { get; } = [];
}
