using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace TracePulse.Api.Data;

public sealed class AppDb(DbContextOptions<AppDb> options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<Team> Teams => Set<Team>();
    public DbSet<Invite> Invites => Set<Invite>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Monitor> Monitors => Set<Monitor>();
    public DbSet<CheckResult> CheckResults => Set<CheckResult>();
    public DbSet<DailyStat> DailyStats => Set<DailyStat>();
    public DbSet<Incident> Incidents => Set<Incident>();
    public DbSet<Alert> Alerts => Set<Alert>();
    public DbSet<StatusPage> StatusPages => Set<StatusPage>();
    public DbSet<IncidentEvent> IncidentEvents => Set<IncidentEvent>();
    public DbSet<Maintenance> Maintenances => Set<Maintenance>();
    public DbSet<IngestKey> IngestKeys => Set<IngestKey>();
    public DbSet<Span> Spans => Set<Span>();
    public DbSet<LogLine> Logs => Set<LogLine>();
    public DbSet<Service> Services => Set<Service>();
    public DbSet<Release> Releases => Set<Release>();
    public DbSet<ServiceHour> ServiceHours => Set<ServiceHour>();
    public DbSet<Goal> Goals => Set<Goal>();
    public DbSet<ApiCollection> ApiCollections => Set<ApiCollection>();
    public DbSet<ApiRun> ApiRuns => Set<ApiRun>();
    /// <summary>The keys of the session cookies, so people stay signed in after a new version starts.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void ConfigureConventions(ModelConfigurationBuilder conventions) => conventions.Properties<Enum>().HaveConversion<string>().HaveMaxLength(20);

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Team>(team =>
        {
            team.Property(x => x.Name).HasMaxLength(80);
            team.Property(x => x.WebhookUrl).HasMaxLength(2000);
        });
        model.Entity<Invite>(invite =>
        {
            invite.Property(x => x.Hash).HasMaxLength(64);
            invite.HasIndex(x => x.Hash).IsUnique();
        });
        model.Entity<AuditEntry>(entry =>
        {
            entry.Property(x => x.Who).HasMaxLength(80);
            entry.Property(x => x.Text).HasMaxLength(300);
            entry.HasIndex(x => new { x.TeamId, x.At });
        });
        model.Entity<User>(user =>
        {
            user.Property(x => x.Email).HasMaxLength(254);
            user.Property(x => x.Name).HasMaxLength(80);
            user.HasOne(x => x.Team).WithMany(x => x.Members).HasForeignKey(x => x.TeamId);
            user.HasIndex(x => x.Email).IsUnique();
        });
        model.Entity<Monitor>(monitor =>
        {
            monitor.Property(x => x.Name).HasMaxLength(80);
            monitor.Property(x => x.Url).HasMaxLength(2000);
            monitor.Property(x => x.Method).HasMaxLength(8);
            monitor.Property(x => x.Keyword).HasMaxLength(200);
            monitor.Property(x => x.LastError).HasMaxLength(300);
            monitor.Property(x => x.Service).HasMaxLength(100);
            monitor.Property(x => x.RecordType).HasMaxLength(5);
            monitor.Property(x => x.BeatToken).HasMaxLength(32);
            monitor.HasIndex(x => x.BeatToken).IsUnique();
            monitor.HasOne(x => x.Collection).WithMany().HasForeignKey(x => x.CollectionId).OnDelete(DeleteBehavior.Cascade);
            // The worker looks for due monitors every few seconds.
            monitor.HasIndex(x => x.NextCheckAt).HasFilter("not is_paused");
        });
        model.Entity<CheckResult>(check =>
        {
            check.Property(x => x.Error).HasMaxLength(300);
            check.Property(x => x.TraceId).HasMaxLength(32);
            check.HasOne(x => x.Monitor).WithMany().HasForeignKey(x => x.MonitorId);
            check.HasIndex(x => new { x.MonitorId, x.CheckedAt });
            check.HasIndex(x => x.CheckedAt);
        });
        model.Entity<DailyStat>(day =>
        {
            day.HasKey(x => new { x.MonitorId, x.Day });
            day.HasOne(x => x.Monitor).WithMany().HasForeignKey(x => x.MonitorId);
        });
        model.Entity<Incident>(incident =>
        {
            incident.Property(x => x.Cause).HasMaxLength(300);
            incident.Property(x => x.Service).HasMaxLength(100);
            incident.HasOne(x => x.Assignee).WithMany().HasForeignKey(x => x.AssigneeId).OnDelete(DeleteBehavior.SetNull);
            incident.HasIndex(x => new { x.TeamId, x.StartedAt });
            incident.HasIndex(x => new { x.TeamId, x.Service }).IsUnique().HasFilter("resolved_at is null and service is not null").HasDatabaseName("ix_incidents_one_open_for_service");
            incident.HasOne(x => x.Monitor).WithMany(x => x.Incidents).HasForeignKey(x => x.MonitorId).OnDelete(DeleteBehavior.Cascade);
            incident.HasIndex(x => new { x.MonitorId, x.StartedAt });
            // The database itself makes sure that a monitor has at most one open incident.
            incident.HasIndex(x => x.MonitorId).IsUnique().HasFilter("resolved_at is null").HasDatabaseName("ix_incidents_one_open");
        });
        model.Entity<Alert>(alert =>
        {
            alert.Property(x => x.LastError).HasMaxLength(300);
            alert.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
            alert.HasOne(x => x.Incident).WithMany().HasForeignKey(x => x.IncidentId);
            alert.HasIndex(x => x.NextAttemptAt).HasFilter("next_attempt_at is not null");
        });
        model.Entity<StatusPage>(page =>
        {
            page.Property(x => x.Slug).HasMaxLength(50);
            page.Property(x => x.Title).HasMaxLength(80);
            page.Property(x => x.Description).HasMaxLength(300);
            page.HasIndex(x => x.Slug).IsUnique();
            page.HasMany(x => x.Monitors).WithMany().UsingEntity("status_page_monitors");
        });
        model.Entity<IncidentEvent>(step =>
        {
            step.Property(x => x.Who).HasMaxLength(80);
            step.Property(x => x.Text).HasMaxLength(1000);
            step.HasOne(x => x.Incident).WithMany(x => x.Events).HasForeignKey(x => x.IncidentId);
        });
        model.Entity<Maintenance>(work =>
        {
            work.Property(x => x.Title).HasMaxLength(120);
            work.HasIndex(x => new { x.TeamId, x.EndsAt });
            work.HasMany(x => x.Monitors).WithMany().UsingEntity("maintenance_monitors");
        });
        model.Entity<IngestKey>(key =>
        {
            key.Property(x => x.Name).HasMaxLength(80);
            key.Property(x => x.Hash).HasMaxLength(64);
            key.Property(x => x.Ending).HasMaxLength(4);
            key.HasIndex(x => x.Hash).IsUnique();
        });
        model.Entity<Span>(span =>
        {
            span.Property(x => x.TraceId).HasMaxLength(32);
            span.Property(x => x.SpanId).HasMaxLength(16);
            span.Property(x => x.ParentId).HasMaxLength(16);
            span.Property(x => x.Service).HasMaxLength(100);
            span.Property(x => x.Name).HasMaxLength(200);
            span.Property(x => x.Target).HasMaxLength(100);
            span.Property(x => x.Error).HasMaxLength(300);
            span.Property(x => x.Attributes).HasColumnType("jsonb");
            // A sender repeats what got no answer. The second copy finds this index and is left out.
            span.HasIndex(x => new { x.TeamId, x.TraceId, x.SpanId }).IsUnique();
            span.HasIndex(x => new { x.TeamId, x.StartedAt });
            span.HasIndex(x => x.StartedAt);
        });
        model.Entity<LogLine>(line =>
        {
            line.Property(x => x.TraceId).HasMaxLength(32);
            line.Property(x => x.SpanId).HasMaxLength(16);
            line.Property(x => x.Service).HasMaxLength(100);
            line.Property(x => x.Text).HasMaxLength(4000);
            line.Property(x => x.Attributes).HasColumnType("jsonb");
            line.HasIndex(x => new { x.TeamId, x.At });
            line.HasIndex(x => new { x.TeamId, x.TraceId }).HasFilter("trace_id is not null");
            line.HasIndex(x => x.At);
        });
        model.Entity<Service>(service =>
        {
            service.HasKey(x => new { x.TeamId, x.Name });
            service.Property(x => x.Name).HasMaxLength(100);
        });
        model.Entity<Release>(release =>
        {
            release.HasKey(x => new { x.TeamId, x.Service, x.Version });
            release.Property(x => x.Service).HasMaxLength(100);
            release.Property(x => x.Version).HasMaxLength(60);
        });
        model.Entity<ServiceHour>(hour =>
        {
            hour.HasKey(x => new { x.TeamId, x.Service, x.Hour });
            hour.Property(x => x.Service).HasMaxLength(100);
        });
        model.Entity<Goal>(goal =>
        {
            goal.Property(x => x.Name).HasMaxLength(80);
            goal.Property(x => x.Service).HasMaxLength(100);
            goal.HasOne(x => x.Monitor).WithMany().HasForeignKey(x => x.MonitorId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<ApiCollection>(collection =>
        {
            collection.Property(x => x.Name).HasMaxLength(80);
            collection.Property(x => x.Requests).HasColumnType("jsonb");
        });
        model.Entity<ApiRun>(run =>
        {
            run.Property(x => x.Environment).HasMaxLength(40);
            run.Property(x => x.Results).HasColumnType("jsonb");
            run.HasIndex(x => new { x.CollectionId, x.StartedAt });
        });
    }
}
