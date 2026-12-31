namespace TracePulse.Api.Data;

public enum MonitorState { Pending, Up, Down }
public enum Role { Viewer, Responder, Owner }

/// <summary>Owns everything. A person belongs to one team, and a new account starts its own.</summary>
public sealed class Team
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public string? WebhookUrl { get; set; }
    /// <summary>A temporary team with example history. It is deleted after a day.</summary>
    public bool IsDemo { get; init; }
    public DateTime CreatedAt { get; init; }
    /// <summary>How many spans and logs came in on this day, for the daily limit.</summary>
    public DateOnly? IntakeDay { get; set; }
    public int IntakeCount { get; set; }
    public List<User> Members { get; } = [];
}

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
    public bool IsDemo { get; init; }
    public DateTime CreatedAt { get; init; }
    public Guid TeamId { get; init; }
    public Team? Team { get; init; }
    public Role Role { get; set; } = Role.Owner;
}

/// <summary>An invitation is a link. Only the fingerprint of its secret is stored.</summary>
public sealed class Invite
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid TeamId { get; init; }
    public Team? Team { get; init; }
    public required string Hash { get; init; }
    public Role Role { get; init; }
    public DateTime ExpiresAt { get; init; }
}

/// <summary>Who changed what. Entries are only added.</summary>
public sealed class AuditEntry
{
    public long Id { get; init; }
    public Guid TeamId { get; init; }
    public Team? Team { get; init; }
    public DateTime At { get; init; }
    public required string Who { get; init; }
    public required string Text { get; init; }
}

/// <summary>What is checked: a page, a name, a certificate, a job that reports by itself, or a collection of API tests.</summary>
public enum MonitorKind { Http, Dns, Certificate, Heartbeat, Tests }

public sealed class Monitor
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid TeamId { get; init; }
    public Team? Team { get; init; }
    public MonitorKind Kind { get; init; }
    public required string Name { get; set; }
    /// <summary>The address. For a name or a certificate it is only the host, and a heartbeat has none.</summary>
    public required string Url { get; set; }
    /// <summary>The service that answers here, by its name in the traces. It leads from an incident to its cause.</summary>
    public string? Service { get; set; }
    /// <summary>For names: A, AAAA, CNAME, MX, NS or TXT.</summary>
    public string? RecordType { get; set; }
    /// <summary>For certificates: how many days before the end the check fails.</summary>
    public int WarnDays { get; set; } = 14;
    /// <summary>For heartbeats: the secret part of the address that the job calls.</summary>
    public string? BeatToken { get; init; }
    public int GraceSeconds { get; set; } = 300;
    public DateTime? LastBeatAt { get; set; }
    public Guid? CollectionId { get; set; }
    public ApiCollection? Collection { get; init; }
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
    /// <summary>The check sends it along, so a service that sends traces shows the same request from inside.</summary>
    public string? TraceId { get; init; }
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

/// <summary>Something is broken: either a monitor fails, or the traces of a service show too many errors or slow answers.</summary>
public sealed class Incident
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid TeamId { get; init; }
    public Team? Team { get; init; }
    public Guid? MonitorId { get; init; }
    public Monitor? Monitor { get; init; }
    /// <summary>The service where the errors begin. Services that only pass them on do not get their own incident.</summary>
    public string? Service { get; init; }
    public DateTime StartedAt { get; init; }
    public DateTime? ResolvedAt { get; set; }
    public required string Cause { get; set; }
    public DateTime? AcknowledgedAt { get; set; }
    public Guid? AssigneeId { get; set; }
    public User? Assignee { get; init; }
    public List<IncidentEvent> Events { get; } = [];
    /// <summary>What to call it in a message.</summary>
    public string Subject => Monitor?.Name ?? Service ?? "";
}

public enum IncidentStep { Opened, Alerted, Acknowledged, Assigned, Note, Changed, Resolved }

/// <summary>One line in the timeline of an incident.</summary>
public sealed class IncidentEvent
{
    public long Id { get; init; }
    public Guid IncidentId { get; init; }
    public Incident? Incident { get; init; }
    public DateTime At { get; init; }
    public IncidentStep Step { get; init; }
    /// <summary>Null when TracePulse did it by itself.</summary>
    public string? Who { get; init; }
    public string? Text { get; init; }
}

/// <summary>Planned work. Checks go on, but their failures open no incident and do not count against the uptime.</summary>
public sealed class Maintenance
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid TeamId { get; init; }
    public Team? Team { get; init; }
    public required string Title { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    /// <summary>Empty means everything.</summary>
    public List<Monitor> Monitors { get; } = [];
}

public enum AlertChannel { Email, Webhook }

/// <summary>A message that is saved together with the incident and sent afterwards, so a crash can't lose it.</summary>
public sealed class Alert
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid IncidentId { get; init; }
    public Incident? Incident { get; init; }
    public AlertChannel Channel { get; init; }
    /// <summary>The person who gets the email.</summary>
    public Guid? UserId { get; init; }
    public User? User { get; init; }
    /// <summary>False when something broke, true when it works again.</summary>
    public bool Recovered { get; init; }
    public int Attempts { get; set; }
    public DateTime? NextAttemptAt { get; set; }
    public DateTime? SentAt { get; set; }
    public string? LastError { get; set; }
}

public sealed class StatusPage
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid TeamId { get; init; }
    public Team? Team { get; init; }
    public required string Slug { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedAt { get; init; }
    public List<Monitor> Monitors { get; } = [];
}

/// <summary>Lets a program send traces and logs. Only the fingerprint is stored, so a lost key is replaced, not read again.</summary>
public sealed class IngestKey
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid TeamId { get; init; }
    public Team? Team { get; init; }
    public required string Name { get; init; }
    public required string Hash { get; init; }
    public required string Ending { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? LastUsedAt { get; set; }
}

public enum SpanKind { Internal, Server, Client, Producer, Consumer }

/// <summary>One step of a request, as OpenTelemetry describes it.</summary>
public sealed class Span
{
    public long Id { get; init; }
    public Guid TeamId { get; init; }
    public Team? Team { get; init; }
    public required string TraceId { get; init; }
    public required string SpanId { get; init; }
    public string? ParentId { get; init; }
    public required string Service { get; init; }
    public required string Name { get; init; }
    public SpanKind Kind { get; init; }
    /// <summary>True when the service was asked to do something here. Only these count as requests.</summary>
    public bool IsEntry { get; init; }
    /// <summary>The database, queue or address that a client step talks to.</summary>
    public string? Target { get; init; }
    public DateTime StartedAt { get; init; }
    public double DurationMs { get; init; }
    public bool IsError { get; init; }
    public string? Error { get; init; }
    /// <summary>The other values as JSON.</summary>
    public string? Attributes { get; init; }
}

public sealed class LogLine
{
    public long Id { get; init; }
    public Guid TeamId { get; init; }
    public Team? Team { get; init; }
    public string? TraceId { get; init; }
    public string? SpanId { get; init; }
    public required string Service { get; init; }
    public DateTime At { get; init; }
    /// <summary>The number from OpenTelemetry: 1 trace, 5 debug, 9 info, 13 warning, 17 error, 21 fatal.</summary>
    public int Severity { get; init; }
    public required string Text { get; init; }
    public string? Attributes { get; init; }
}

/// <summary>A program that has sent traces, and when it counts as broken.</summary>
public sealed class Service
{
    public Guid TeamId { get; init; }
    public Team? Team { get; init; }
    public required string Name { get; init; }
    public DateTime FirstSeenAt { get; init; }
    public DateTime LastSeenAt { get; init; }
    public double MaxErrorPercent { get; set; } = 10;
    /// <summary>Null means that slow answers open no incident.</summary>
    public int? MaxP95Ms { get; set; }
}

/// <summary>The first time a version of a service was seen. Many incidents begin with one.</summary>
public sealed class Release
{
    public Guid TeamId { get; init; }
    public Team? Team { get; init; }
    public required string Service { get; init; }
    public required string Version { get; init; }
    public DateTime FirstSeenAt { get; init; }
}

/// <summary>One hour of a service. It stays after the single spans are deleted, so goals can look back a month.</summary>
public sealed class ServiceHour
{
    public Guid TeamId { get; init; }
    public Team? Team { get; init; }
    public required string Service { get; init; }
    public DateTime Hour { get; init; }
    public int Requests { get; init; }
    public int Errors { get; init; }
    /// <summary>How many requests worked and took at most 50, 100, 250, 500, 1000, 2500 and 5000 ms.</summary>
    public required int[] Within { get; init; }
}

public enum GoalKind { Available, Fast }

/// <summary>A goal for a monitor or a service, like "99.5% of the requests in 30 days are good".</summary>
public sealed class Goal
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid TeamId { get; init; }
    public Team? Team { get; init; }
    public required string Name { get; set; }
    public GoalKind Kind { get; set; }
    public Guid? MonitorId { get; set; }
    public Monitor? Monitor { get; init; }
    public string? Service { get; set; }
    public int? WithinMs { get; set; }
    public double Target { get; set; }
    public int Days { get; set; }
}

/// <summary>Requests that run one after the other against an API, each with what its answer must be like.</summary>
public sealed class ApiCollection
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid TeamId { get; init; }
    public Team? Team { get; init; }
    public required string Name { get; set; }
    /// <summary>The environments with their variables, as encrypted JSON, because variables can hold keys.</summary>
    public required string Environments { get; set; }
    /// <summary>The requests as JSON. They are always read and saved together.</summary>
    public required string Requests { get; set; }
    public DateTime CreatedAt { get; init; }
}

public sealed class ApiRun
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid CollectionId { get; init; }
    public ApiCollection? Collection { get; init; }
    public DateTime StartedAt { get; init; }
    public required string Environment { get; init; }
    public int Passed { get; init; }
    public int Failed { get; init; }
    public int DurationMs { get; init; }
    public required string Results { get; init; }
}
