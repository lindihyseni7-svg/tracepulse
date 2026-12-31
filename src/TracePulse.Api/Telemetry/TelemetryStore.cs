using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using TracePulse.Api.Data;

namespace TracePulse.Api.Telemetry;

public static class Keeping
{
    /// <summary>Single spans and logs are big, and a free database is small. The hours stay for 90 days.</summary>
    public static readonly TimeSpan Details = TimeSpan.FromDays(3);
    /// <summary>The limits in milliseconds that a goal can use, because the hours count along them.</summary>
    public static readonly int[] Steps = [50, 100, 250, 500, 1000, 2500, 5000];
}

/// <summary>Saves spans and logs in one statement for a whole message.</summary>
public sealed class TelemetryStore(AppDb db, TimeProvider clock, IConfiguration configuration)
{
    public int MostPerDay => configuration.GetValue("Telemetry:MostPerDay", 20_000);

    /// <summary>Counts what comes in. Returns false when the team has used up the day.</summary>
    public async Task<bool> TakeAsync(Guid teamId, int count, CancellationToken cancel)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        return await db.Database.ExecuteSqlAsync($"""
            update teams set intake_count = (case when intake_day = {today} then intake_count else 0 end) + {count}, intake_day = {today}
            where id = {teamId} and (case when intake_day = {today} then intake_count else 0 end) + {count} <= {MostPerDay}
            """, cancel) == 1;
    }

    /// <summary>True for a time that can still be shown. The clock of a sender may be a little ahead.</summary>
    public bool IsRecent(DateTime at) => clock.GetUtcNow().UtcDateTime is var now && at > now - Keeping.Details && at < now.AddMinutes(10);

    public async Task SaveAsync(Guid teamId, IReadOnlyList<SpanInput> spans, CancellationToken cancel)
    {
        if (spans.Count == 0) return;
        await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancel) : null;
        // Sorted, so two messages at the same time touch the same rows in the same order and never wait for each other in a circle.
        var services = spans.GroupBy(x => x.Service).OrderBy(x => x.Key, StringComparer.Ordinal).ToList();
        await RunAsync("""
            insert into services (team_id, name, first_seen_at, last_seen_at, max_error_percent)
            select @team, name, first, last, 10 from unnest(@names, @firsts, @lasts) as x(name, first, last) order by name
            on conflict (team_id, name) do update set last_seen_at = greatest(services.last_seen_at, excluded.last_seen_at), first_seen_at = least(services.first_seen_at, excluded.first_seen_at)
            """, cancel, ("team", teamId), ("names", services.Select(x => x.Key).ToArray()), ("firsts", services.Select(x => x.Min(s => s.StartedAt)).ToArray()), ("lasts", services.Select(x => x.Max(s => s.StartedAt)).ToArray()));

        var releases = spans.Where(x => x.Version is { Length: > 0 }).GroupBy(x => (x.Service, x.Version)).OrderBy(x => x.Key.Service, StringComparer.Ordinal).ThenBy(x => x.Key.Version, StringComparer.Ordinal).ToList();
        if (releases.Count > 0)
        {
            await RunAsync("""
                insert into releases (team_id, service, version, first_seen_at) select @team, x.* from unnest(@services, @versions, @firsts) as x
                on conflict (team_id, service, version) do update set first_seen_at = least(releases.first_seen_at, excluded.first_seen_at)
                """, cancel, ("team", teamId), ("services", releases.Select(x => x.Key.Service).ToArray()), ("versions", releases.Select(x => x.Key.Version!).ToArray()), ("firsts", releases.Select(x => x.Min(s => s.StartedAt)).ToArray()));
        }

        // Only spans that are really new are counted into the hours, so a repeated message changes nothing.
        await RunAsync($$"""
            with added as (
              insert into spans (team_id, trace_id, span_id, parent_id, service, name, kind, is_entry, target, started_at, duration_ms, is_error, error, attributes)
              select @team, trace_id, span_id, parent_id, service, name, kind, is_entry, target, started_at, duration_ms, is_error, error, attributes::jsonb
              from unnest(@traces, @ids, @parents, @services, @names, @kinds, @entries, @targets, @starts, @durations, @failed, @errors, @attributes)
                as x(trace_id, span_id, parent_id, service, name, kind, is_entry, target, started_at, duration_ms, is_error, error, attributes)
              on conflict do nothing returning service, started_at, duration_ms, is_error, is_entry)
            insert into service_hours (team_id, service, hour, requests, errors, within)
            select @team, service, date_trunc('hour', started_at, 'UTC'), count(*), count(*) filter (where is_error),
              array[{{string.Join(", ", Keeping.Steps.Select(step => $"count(*) filter (where not is_error and duration_ms <= {step})::int"))}}]
            from added where is_entry group by service, date_trunc('hour', started_at, 'UTC') order by 2, 3
            on conflict (team_id, service, hour) do update set requests = service_hours.requests + excluded.requests, errors = service_hours.errors + excluded.errors,
              within = (select array_agg(old + new order by place) from unnest(service_hours.within, excluded.within) with ordinality as x(old, new, place))
            """, cancel, ("team", teamId),
            ("traces", spans.Select(x => x.TraceId).ToArray()), ("ids", spans.Select(x => x.SpanId).ToArray()), ("parents", spans.Select(x => x.ParentId).ToArray()),
            ("services", spans.Select(x => x.Service).ToArray()), ("names", spans.Select(x => x.Name).ToArray()), ("kinds", spans.Select(x => x.Kind.ToString()).ToArray()),
            ("entries", spans.Select(x => x.IsEntry).ToArray()), ("targets", spans.Select(x => x.Target).ToArray()), ("starts", spans.Select(x => x.StartedAt).ToArray()),
            ("durations", spans.Select(x => x.DurationMs).ToArray()), ("failed", spans.Select(x => x.IsError).ToArray()), ("errors", spans.Select(x => x.Error).ToArray()),
            ("attributes", spans.Select(x => x.Attributes).ToArray()));
        if (transaction is not null) await transaction.CommitAsync(cancel);
    }

    public Task SaveAsync(Guid teamId, IReadOnlyList<LogInput> logs, CancellationToken cancel) => logs.Count == 0 ? Task.CompletedTask : RunAsync("""
        insert into logs (team_id, trace_id, span_id, service, at, severity, text, attributes)
        select @team, trace_id, span_id, service, at, severity, text, attributes::jsonb
        from unnest(@traces, @spans, @services, @times, @severities, @texts, @attributes) as x(trace_id, span_id, service, at, severity, text, attributes)
        """, cancel, ("team", teamId), ("traces", logs.Select(x => x.TraceId).ToArray()), ("spans", logs.Select(x => x.SpanId).ToArray()), ("services", logs.Select(x => x.Service).ToArray()),
        ("times", logs.Select(x => x.At).ToArray()), ("severities", logs.Select(x => x.Severity).ToArray()), ("texts", logs.Select(x => x.Text).ToArray()), ("attributes", logs.Select(x => x.Attributes).ToArray()));

    private Task RunAsync(string sql, CancellationToken cancel, params (string Name, object Value)[] values) =>
        db.Database.ExecuteSqlRawAsync(sql, values.Select(x => (object)(x.Value is string?[] texts
            ? new NpgsqlParameter(x.Name, NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = texts }
            : new NpgsqlParameter(x.Name, x.Value))), cancel);
}
