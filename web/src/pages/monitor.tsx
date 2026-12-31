import { useMutation, useQueryClient } from "@tanstack/react-query";
import { ArrowLeft, Pause, Pencil, Play, RefreshCw, Trash2 } from "lucide-react";
import { useState } from "react";
import { Link, useNavigate, useParams } from "react-router";
import { IncidentList } from "../components/incident-list";
import { ResponseChart } from "../components/response-chart";
import { UptimeBars } from "../components/uptime-bars";
import { Button, Choice, Confirm, Copy, Loading, PageHead, Panel, Problem, StateMark } from "../components/ui";
import { api, useLive, useMe } from "../lib/api";
import { ago, everyText, ms, percent, plural, showDay, showTime, uptime } from "../lib/format";
import type { Check, Incident, Monitor, Range, Series } from "../lib/types";
import { kinds, MonitorForm } from "./monitor-form";

const ranges = [["24h", "Day"], ["7d", "Week"], ["30d", "Month"]] as const;

export function MonitorPage() {
  const { id = "" } = useParams();
  const client = useQueryClient();
  const navigate = useNavigate();
  const [range, setRange] = useState<Range>("24h");
  const [open, setOpen] = useState<"edit" | "delete" | null>(null);
  const canChange = useMe().data?.role !== "Viewer";
  const monitor = useLive<Monitor>(`/monitors/${id}`);
  const series = useLive<Series>(`/monitors/${id}/series?range=${range}`);
  const checks = useLive<Check[]>(`/monitors/${id}/checks`);
  const incidents = useLive<Incident[]>(`/incidents?monitorId=${id}`);
  const act = useMutation({ mutationFn: (action: "pause" | "resume" | "check") => api(`/monitors/${id}/${action}`, "POST"), onSettled: () => client.invalidateQueries() });
  const remove = useMutation({ mutationFn: () => api(`/monitors/${id}`, "DELETE"), onSuccess: async () => { await navigate("/monitors"); void client.invalidateQueries(); } });

  const back = <Link to="/monitors" className="mb-3 inline-flex items-center gap-1.5 text-sm font-semibold text-muted hover:text-ink"><ArrowLeft size={16} aria-hidden />All monitors</Link>;
  if (monitor.isPending) return <Loading />;
  if (!monitor.data) return <><PageHead title="Monitor" above={back} /><Problem error={monitor.error} /></>;
  const now = monitor.data;
  // The query reads it on every refresh, so "today" is close enough.
  const daysLeft = now.certificateExpiresAt ? Math.floor((Date.parse(now.certificateExpiresAt) - monitor.dataUpdatedAt) / 86_400_000) : null;
  const beat = `./backup.sh && curl -fsS ${window.location.origin}${now.beatPath} || curl -fsS ${window.location.origin}${now.beatPath}/fail`;
  const isBeat = now.kind === "Heartbeat";
  const numbers: [string, string, string?][] = [
    [isBeat ? "On time" : "Uptime", series.data ? percent(series.data.checks, series.data.failed) : "–", series.data ? isBeat ? plural(series.data.checks, "report") : plural(series.data.checks, "check") : undefined],
    ...(isBeat ? [] : [["Average", ms(series.data?.averageMs ?? null)], ["95 of 100 answer within", ms(series.data?.p95Ms ?? null)]] as [string, string][]),
    ...(now.kind === "Http" || now.kind === "Certificate" ? [["Certificate", daysLeft === null ? "–" : daysLeft < 0 ? "Ended" : `${daysLeft} days left`, now.certificateExpiresAt ? `until ${showDay(now.certificateExpiresAt)}` : undefined]] as [string, string, string?][] : []),
  ];
  return (
    <>
      <PageHead title={now.name} above={back} action={canChange && <>
        {now.kind !== "Heartbeat" && <Button look="plain" busy={act.isPending && act.variables === "check"} disabled={now.isPaused} onClick={() => act.mutate("check")}><RefreshCw size={16} aria-hidden />Check now</Button>}
        <Button look="plain" onClick={() => act.mutate(now.isPaused ? "resume" : "pause")}>{now.isPaused ? <Play size={16} aria-hidden /> : <Pause size={16} aria-hidden />}{now.isPaused ? "Go on" : "Pause"}</Button>
        <Button look="plain" onClick={() => setOpen("edit")}><Pencil size={16} aria-hidden />Change</Button>
        <Button look="danger" onClick={() => setOpen("delete")}><Trash2 size={16} aria-hidden />Delete</Button>
      </>}>
        <p className="flex flex-wrap items-center gap-x-4 gap-y-1"><StateMark state={now.state} paused={now.isPaused} />{now.kind === "Http" ? <a href={now.url} target="_blank" rel="noreferrer" className="break-all underline underline-offset-4">{now.url}</a> : now.kind === "Tests" ? <Link to={`/tests/${now.collectionId}`} className="underline underline-offset-4">Open the tests</Link> : now.url && <span className="break-all">{now.url}{now.recordType && `, ${now.recordType}`}</span>}<span>{kinds[now.kind].name}, {everyText(now.intervalSeconds)}{now.lastCheckedAt && `, ${isBeat ? "reported" : "checked"} ${ago(now.lastCheckedAt)}`}</span>{now.service && <Link to={`/services/${encodeURIComponent(now.service)}`} className="underline underline-offset-4">{now.service}</Link>}</p>
      </PageHead>
      <div className="space-y-6">
        <Problem error={act.error} />
        {now.state === "Down" && !now.isPaused && now.lastError && <p role="status" className="flex flex-wrap items-center justify-between gap-3 rounded-xl bg-down-soft px-5 py-4 font-semibold text-down">{now.lastError}{now.incidentId && <Link to={`/incidents/${now.incidentId}`} className="text-sm underline underline-offset-4">Open the incident</Link>}</p>}
        {now.isPlanned && <p className="rounded-xl bg-late-soft px-5 py-4 text-sm font-semibold text-late">Work is planned right now. Failed checks open no incident.</p>}
        {now.beatPath && <Panel title="Report from your job" note="Call this address at the end of each run. With /fail at the end, it reports a problem."><div className="night relative m-5 rounded-xl"><div className="absolute top-1.5 right-1.5 rounded-md bg-panel"><Copy text={beat} /></div><pre tabIndex={0} aria-label="Command for the job" className="p-4 pt-11 font-mono text-[13px] break-all whitespace-pre-wrap">{beat}</pre></div></Panel>}
        <Panel title={isBeat ? "Reports" : "Response time"} action={<Choice<Range> label="Time" value={range} options={ranges} onChange={setRange} />}>
          <dl className="grid grid-cols-2 gap-5 px-5 pt-4 lg:grid-cols-4">{numbers.map(([label, value, note]) => <div key={label}><dt className="text-sm text-muted">{label}</dt><dd className="mt-0.5 text-2xl font-bold tabular-nums">{value}{note && <span className="block text-xs font-normal text-muted">{note}</span>}</dd></div>)}</dl>
          {isBeat ? <div className="pb-5" /> : <div className="p-5">{series.data ? <ResponseChart key={range} series={series.data} /> : series.error ? <Problem error={series.error} /> : <Loading />}</div>}
        </Panel>
        <Panel title="Last 90 days" action={<span className="font-bold tabular-nums">{uptime(now.days)}</span>}><div className="p-5"><UptimeBars days={now.days} tall /></div></Panel>
        <div className="grid grid-cols-1 items-start gap-6 lg:grid-cols-2">
          <Panel title="Incidents">{incidents.data ? <IncidentList items={incidents.data.slice(0, 8)} empty="None so far." /> : <div className="px-5"><Loading /></div>}</Panel>
          <Panel title={isBeat ? "Latest reports" : "Latest checks"}>
            {checks.data?.length ? <ul className="divide-y divide-line pt-2">{checks.data.slice(0, 8).map((check) => <li key={check.checkedAt} className="flex items-center justify-between gap-4 px-5 py-2.5 text-sm"><span className="flex min-w-0 items-center gap-3"><StateMark state={check.isUp ? "Up" : "Down"} /><span className="truncate text-muted">{check.error ?? (check.statusCode ? `Status ${check.statusCode}` : isBeat ? "Reported" : "Fine")}</span></span><span className="flex shrink-0 flex-wrap justify-end gap-x-3 text-right">{check.traceId && <Link to={`/traces/${check.traceId}`} className="font-semibold text-accent underline underline-offset-4">Trace</Link>}{!isBeat && <span className="tabular-nums">{ms(check.responseMs)}</span>}<span className="text-muted">{showTime(check.checkedAt)}</span></span></li>)}</ul> : <p className="px-5 py-8 text-muted">{isBeat ? "Your job has not reported yet." : "The first check starts in a few seconds."}</p>}
          </Panel>
        </div>
      </div>
      {open === "edit" && <MonitorForm monitor={now} onClose={() => setOpen(null)} />}
      {open === "delete" && <Confirm title={`Delete ${now.name}?`} text="Its history and incidents are deleted too. This can't be undone." action="Delete monitor" busy={remove.isPending} error={remove.error} onYes={() => remove.mutate()} onClose={() => setOpen(null)} />}
    </>
  );
}
