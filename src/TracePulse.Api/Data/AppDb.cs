using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace TracePulse.Api.Data;

public sealed class AppDb(DbContextOptions<AppDb> options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Monitor> Monitors => Set<Monitor>();
    public DbSet<CheckResult> CheckResults => Set<CheckResult>();
    public DbSet<DailyStat> DailyStats => Set<DailyStat>();
    public DbSet<Incident> Incidents => Set<Incident>();
    public DbSet<Alert> Alerts => Set<Alert>();
    public DbSet<StatusPage> StatusPages => Set<StatusPage>();
    /// <summary>The keys of the session cookies, so people stay signed in after a new version starts.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void ConfigureConventions(ModelConfigurationBuilder conventions) => conventions.Properties<Enum>().HaveConversion<string>().HaveMaxLength(20);

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<User>(user =>
        {
            user.Property(x => x.Email).HasMaxLength(254);
            user.Property(x => x.Name).HasMaxLength(80);
            user.Property(x => x.WebhookUrl).HasMaxLength(2000);
            user.HasIndex(x => x.Email).IsUnique();
        });
        model.Entity<Monitor>(monitor =>
        {
            monitor.Property(x => x.Name).HasMaxLength(80);
            monitor.Property(x => x.Url).HasMaxLength(2000);
            monitor.Property(x => x.Method).HasMaxLength(8);
            monitor.Property(x => x.Keyword).HasMaxLength(200);
            monitor.Property(x => x.LastError).HasMaxLength(300);
            monitor.HasOne(x => x.User).WithMany(x => x.Monitors).HasForeignKey(x => x.UserId);
            // The worker looks for due monitors every few seconds.
            monitor.HasIndex(x => x.NextCheckAt).HasFilter("not is_paused");
        });
        model.Entity<CheckResult>(check =>
        {
            check.Property(x => x.Error).HasMaxLength(300);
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
            incident.HasOne(x => x.Monitor).WithMany(x => x.Incidents).HasForeignKey(x => x.MonitorId);
            incident.HasIndex(x => new { x.MonitorId, x.StartedAt });
            // The database itself makes sure that a monitor has at most one open incident.
            incident.HasIndex(x => x.MonitorId).IsUnique().HasFilter("resolved_at is null").HasDatabaseName("ix_incidents_one_open");
        });
        model.Entity<Alert>(alert =>
        {
            alert.Property(x => x.LastError).HasMaxLength(300);
            alert.HasOne(x => x.Incident).WithMany().HasForeignKey(x => x.IncidentId);
            alert.HasIndex(x => x.NextAttemptAt).HasFilter("next_attempt_at is not null");
        });
        model.Entity<StatusPage>(page =>
        {
            page.Property(x => x.Slug).HasMaxLength(50);
            page.Property(x => x.Title).HasMaxLength(80);
            page.Property(x => x.Description).HasMaxLength(300);
            page.HasIndex(x => x.Slug).IsUnique();
            page.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
            page.HasMany(x => x.Monitors).WithMany().UsingEntity("status_page_monitors");
        });
    }
}
