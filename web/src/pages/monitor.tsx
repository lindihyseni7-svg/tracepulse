import { useMutation, useQueryClient } from "@tanstack/react-query";
import { ArrowLeft, Pause, Pencil, Play, RefreshCw, Trash2 } from "lucide-react";
import { useState } from "react";
import { Link, useNavigate, useParams } from "react-router";
import { IncidentList } from "../components/incident-list";
import { ResponseChart } from "../components/response-chart";
import { UptimeBars } from "../components/uptime-bars";
import { Button, Confirm, Loading, PageHead, Panel, Problem, StateMark } from "../components/ui";
import { api, useLive } from "../lib/api";
import { ago, everyText, ms, percent, showDay, showTime, uptime } from "../lib/format";
import type { Check, Incident, Monitor, Range, Series } from "../lib/types";
import { MonitorForm } from "./monitor-form";

const ranges: [Range, string][] = [["24h", "Day"], ["7d", "Week"], ["30d", "Month"]];

export function MonitorPage() {
  const { id = "" } = useParams();
  const client = useQueryClient();
  const navigate = useNavigate();
  const [range, setRange] = useState<Range>("24h");
  const [open, setOpen] = useState<"edit" | "delete" | null>(null);
  const monitor = useLive<Monitor>(`/monitors/${id}`);
  const series = useLive<Series>(`/monitors/${id}/series?range=${range}`);
  const checks = useLive<Check[]>(`/monitors/${id}/checks`);
  const incidents = useLive<Incident[]>(`/incidents?monitorId=${id}`);
  const act = useMutation({ mutationFn: (action: "pause" | "resume" | "check") => api(`/monitors/${id}/${action}`, "POST"), onSettled: () => client.invalidateQueries() });
  const remove = useMutation({ mutationFn: () => api(`/monitors/${id}`, "DELETE"), onSuccess: async () => { await navigate("/monitors"); void client.invalidateQueries(); } });

  const back = <Link to="/monitors" className="mb-5 inline-flex items-center gap-1.5 text-sm font-semibold text-muted hover:text-ink"><ArrowLeft size={16} aria-hidden />All monitors</Link>;
  if (monitor.isPending) return <Loading />;
  if (!monitor.data) return <>{back}<PageHead title="Monitor" /><Problem error={monitor.error} /></>;
  const now = monitor.data;
  // The query reads it on every refresh, so "today" is close enough.
  const daysLeft = now.certificateExpiresAt ? Math.floor((Date.parse(now.certificateExpiresAt) - monitor.dataUpdatedAt) / 86_400_000) : null;
  const numbers: [string, string, string?][] = [
    ["Uptime", series.data ? percent(series.data.checks, series.data.failed) : "–", series.data ? `${series.data.checks} checks` : undefined],
    ["Average", ms(series.data?.averageMs ?? null)], ["95 of 100 answer within", ms(series.data?.p95Ms ?? null)],
    ["Certificate", daysLeft === null ? "–" : daysLeft < 0 ? "Ended" : `${daysLeft} days left`, now.certificateExpiresAt ? `until ${showDay(now.certificateExpiresAt)}` : undefined],
  ];
  return (
    <>
      {back}
      <PageHead title={now.name} action={<>
        <Button look="plain" busy={act.isPending && act.variables === "check"} disabled={now.isPaused} onClick={() => act.mutate("check")}><RefreshCw size={16} aria-hidden />Check now</Button>
        <Button look="plain" onClick={() => act.mutate(now.isPaused ? "resume" : "pause")}>{now.isPaused ? <Play size={16} aria-hidden /> : <Pause size={16} aria-hidden />}{now.isPaused ? "Go on" : "Pause"}</Button>
        <Button look="plain" onClick={() => setOpen("edit")}><Pencil size={16} aria-hidden />Change</Button>
        <Button look="danger" onClick={() => setOpen("delete")}><Trash2 size={16} aria-hidden />Delete</Button>
      </>}>
        <p className="flex flex-wrap items-center gap-x-4 gap-y-1"><StateMark state={now.state} paused={now.isPaused} /><a href={now.url} target="_blank" rel="noreferrer" className="break-all underline underline-offset-4">{now.url}</a><span>{now.method}, {everyText(now.intervalSeconds)}{now.lastCheckedAt && `, checked ${ago(now.lastCheckedAt)}`}</span></p>
      </PageHead>
      <div className="space-y-5">
        <Problem error={act.error} />
        {now.state === "Down" && !now.isPaused && now.lastError && <p role="status" className="rounded-xl bg-down-soft px-5 py-4 font-semibold text-down">{now.lastError}</p>}
        <Panel title="Response time" action={<div role="group" aria-label="Time" className="flex rounded-lg bg-sunk p-1">{ranges.map(([value, label]) => <button key={value} type="button" aria-pressed={range === value} onClick={() => setRange(value)} className={`min-h-8 rounded-md px-3.5 text-sm font-semibold ${range === value ? "bg-panel shadow-sm" : "text-muted hover:text-ink"}`}>{label}</button>)}</div>}>
          <dl className="grid grid-cols-2 gap-5 px-5 pt-4 lg:grid-cols-4">{numbers.map(([label, value, note]) => <div key={label}><dt className="text-sm text-muted">{label}</dt><dd className="mt-0.5 font-mono text-xl font-semibold">{value}{note && <span className="block font-sans text-xs font-normal text-muted">{note}</span>}</dd></div>)}</dl>
          <div className="p-5">{series.data ? <ResponseChart key={range} series={series.data} /> : series.error ? <Problem error={series.error} /> : <Loading />}</div>
        </Panel>
        <Panel title="Last 90 days" action={<span className="font-mono font-semibold">{uptime(now.days)}</span>}><div className="p-5"><UptimeBars days={now.days} tall /></div></Panel>
        <div className="grid items-start gap-5 lg:grid-cols-2">
          <Panel title="Incidents">{incidents.data ? <IncidentList items={incidents.data.slice(0, 8).map((item) => ({ ...item, monitorId: undefined }))} empty="None so far." /> : <div className="px-5"><Loading /></div>}</Panel>
          <Panel title="Latest checks">
            {checks.data?.length ? <ul className="divide-y divide-line pt-2">{checks.data.slice(0, 8).map((check) => <li key={check.checkedAt} className="flex items-center justify-between gap-4 px-5 py-2.5 text-sm"><span className="flex min-w-0 items-center gap-3"><StateMark state={check.isUp ? "Up" : "Down"} /><span className="truncate text-muted">{check.error ?? `Status ${check.statusCode}`}</span></span><span className="shrink-0 text-right"><span className="font-mono">{ms(check.responseMs)}</span><span className="ml-3 text-muted">{showTime(check.checkedAt)}</span></span></li>)}</ul> : <p className="px-5 py-8 text-muted">The first check starts in a few seconds.</p>}
          </Panel>
        </div>
      </div>
      {open === "edit" && <MonitorForm monitor={now} onClose={() => setOpen(null)} />}
      {open === "delete" && <Confirm title={`Delete ${now.name}?`} text="Its history and incidents are deleted too. This can't be undone." action="Delete monitor" busy={remove.isPending} error={remove.error} onYes={() => remove.mutate()} onClose={() => setOpen(null)} />}
    </>
  );
}
