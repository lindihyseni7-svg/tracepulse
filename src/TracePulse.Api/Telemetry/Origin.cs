using TracePulse.Api.Data;

namespace TracePulse.Api.Telemetry;

/// <summary>The part of a span that is needed to find out where a problem begins.</summary>
public sealed record Step(string TraceId, string SpanId, string? ParentId, string Service, string Name, SpanKind Kind, string? Target, DateTime StartedAt, double DurationMs, bool IsError, string? Error);

/// <summary>Finds the step where a problem begins. The same traces always give the same answer.</summary>
public static class Origin
{
    /// <summary>
    /// An error travels up: the payment fails, so the order fails, so the page fails. The first cause is the failed step
    /// that has no failed step below it. When there are several, it is the one that ended first.
    /// </summary>
    public static Step? OfError(IReadOnlyCollection<Step> trace)
    {
        var passedOn = trace.Where(x => x.IsError && x.ParentId is not null).Select(x => x.ParentId).ToHashSet();
        return trace.Where(x => x.IsError && !passedOn.Contains(x.SpanId)).OrderBy(x => x.StartedAt.AddMilliseconds(x.DurationMs)).ThenBy(x => x.SpanId, StringComparer.Ordinal).FirstOrDefault();
    }

    /// <summary>The step that spent the most time itself, without the time in which it waited for the steps below it.</summary>
    public static Step? OfSlowness(IReadOnlyCollection<Step> trace) =>
        OwnTimes(trace).OrderByDescending(x => x.Value).ThenBy(x => x.Key.SpanId, StringComparer.Ordinal).Select(x => x.Key).FirstOrDefault();

    public static Dictionary<Step, double> OwnTimes(IReadOnlyCollection<Step> trace)
    {
        var children = trace.Where(x => x.ParentId is not null).ToLookup(x => x.ParentId!);
        return trace.ToDictionary(x => x, step =>
        {
            // Steps below can run at the same time, so the covered time counts and not the sum.
            var (end, covered) = (step.StartedAt, 0.0);
            var last = step.StartedAt.AddMilliseconds(step.DurationMs);
            foreach (var child in children[step.SpanId].OrderBy(x => x.StartedAt))
            {
                var from = child.StartedAt > end ? child.StartedAt : end;
                var to = child.StartedAt.AddMilliseconds(child.DurationMs);
                if (to > last) to = last;
                if (to <= from) continue;
                covered += (to - from).TotalMilliseconds;
                end = to;
            }
            return Math.Max(0, step.DurationMs - covered);
        });
    }

    /// <summary>The steps from the start of the request down to this one.</summary>
    public static List<Step> PathTo(Step step, IReadOnlyCollection<Step> trace)
    {
        var byId = trace.ToDictionary(x => x.SpanId);
        List<Step> path = [step];
        while (path[0].ParentId is { } parent && byId.TryGetValue(parent, out var above) && !path.Contains(above)) path.Insert(0, above);
        return path;
    }
}
