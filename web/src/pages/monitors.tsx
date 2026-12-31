import { Plus } from "lucide-react";
import { useState } from "react";
import { Link } from "react-router";
import { UptimeBars } from "../components/uptime-bars";
import { Button, Empty, Loading, PageHead, Problem, StateMark } from "../components/ui";
import { useLive, useMe } from "../lib/api";
import { ago, ms, showDay, uptime } from "../lib/format";
import type { Monitor } from "../lib/types";
import { kinds, MonitorForm } from "./monitor-form";

const order = (monitor: Monitor) => (monitor.isPaused ? 3 : { Down: 0, Pending: 1, Up: 2 }[monitor.state]);

export function Monitors() {
  const list = useLive<Monitor[]>("/monitors");
  const me = useMe().data;
  const most = me?.mostMonitors ?? 0;
  const [adding, setAdding] = useState(false);
  const all = list.data ?? [];
  const down = all.filter((monitor) => !monitor.isPaused && monitor.state === "Down").length;
  const add = me?.role !== "Viewer" && <Button onClick={() => setAdding(true)} disabled={all.length >= most}><Plus size={17} aria-hidden />New monitor</Button>;
  return (
    <>
      <PageHead title="Monitors" action={list.data && all.length > 0 && add}>
        {all.length > 0 && <p>{down > 0 ? <span className="font-semibold text-down">{down} of {all.length} {down === 1 ? "is" : "are"} down.</span> : all.some((monitor) => !monitor.isPaused && monitor.state === "Up") ? "Everything that is checked works." : "Waiting for the first check."} {all.length} of {most} monitors used.</p>}
      </PageHead>
      {list.isPending ? <Loading /> : list.error && !list.data ? <Problem error={list.error} /> : all.length === 0 ? <Empty title="Nothing is checked yet" action={add}>Watch a website, an API, a certificate, a DNS name or a job. The first check starts right away.</Empty> : (
        <ul className="space-y-3">
          {all.toSorted((a, b) => order(a) - order(b)).map((monitor) => { const Icon = kinds[monitor.kind].icon; return (
            <li key={monitor.id} className={`relative grid items-center gap-x-8 gap-y-4 rounded-xl border bg-panel p-5 hover:border-muted md:grid-cols-[minmax(0,1fr)_minmax(0,1.3fr)] ${monitor.state === "Down" && !monitor.isPaused ? "border-down/50" : "border-line"}`}>
              <div className="min-w-0">
                <div className="flex items-center gap-3"><Icon size={18} className="shrink-0 text-muted" aria-label={kinds[monitor.kind].name} /><h2 className="truncate font-bold"><Link to={`/monitors/${monitor.id}`} className="after:absolute after:inset-0 after:rounded-xl">{monitor.name}</Link></h2><StateMark state={monitor.state} paused={monitor.isPaused} /></div>
                <p className="mt-0.5 truncate text-sm text-muted">{monitor.url || kinds[monitor.kind].text}{monitor.recordType && `, ${monitor.recordType}`}</p>
                <p className="mt-2 text-sm">{monitor.state === "Down" && !monitor.isPaused ? <span className="text-down">{monitor.lastError}</span> : <span>{monitor.isPlanned ? "Planned work, " : ""}{monitor.kind === "Heartbeat" ? "On time" : monitor.kind === "Certificate" && monitor.certificateExpiresAt ? `Valid until ${showDay(monitor.certificateExpiresAt)}` : ms(monitor.lastResponseMs)}</span>}<span className="text-muted">{monitor.lastCheckedAt ? `, ${monitor.kind === "Heartbeat" ? "reported" : "checked"} ${ago(monitor.lastCheckedAt)}` : monitor.kind === "Heartbeat" ? ", no report yet" : ", not checked yet"}</span></p>
              </div>
              <div className="relative z-10 flex items-start gap-5"><div className="min-w-0 flex-1"><UptimeBars days={monitor.days} /></div><p className="w-20 text-right"><span className="text-lg font-bold tabular-nums">{uptime(monitor.days)}</span><br /><span className="text-xs text-muted">in 90 days</span></p></div>
            </li>
          ); })}
        </ul>
      )}
      {adding && <MonitorForm onClose={() => setAdding(false)} />}
    </>
  );
}
