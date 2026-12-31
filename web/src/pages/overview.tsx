import { useMutation, useQueryClient } from "@tanstack/react-query";
import { ArrowRight, Hammer, Plug, TriangleAlert, Wrench } from "lucide-react";
import { Link } from "react-router";
import { Coast, type Light } from "../components/coast";
import { Spark } from "../components/time-chart";
import { Button, buttonClass, Loading, PageHead, Panel, Problem, StateMark } from "../components/ui";
import { api, useLive, useMe } from "../lib/api";
import { ago, duration, ms, plural, share, uptime } from "../lib/format";
import { healthOf } from "../lib/services";
import type { Goal, Incident, IntakeState, Monitor, ServiceMap } from "../lib/types";

/** Lets a visitor of the demo break the example shop and repair it. */
export function DemoControls() {
  const client = useQueryClient();
  const send = useMutation({ mutationFn: (bankIsSlow: boolean) => api("/demo/traffic", "POST", { bankIsSlow }), onSuccess: () => client.invalidateQueries() });
  return (
    <Panel title="Break it yourself" note="Sends 60 example requests to the shop, the same way as real ones. Then TracePulse looks for the cause.">
      <div className="p-5"><div className="flex flex-wrap gap-2">
        <Button look="danger" busy={send.isPending && send.variables} disabled={send.isPending} onClick={() => send.mutate(true)}><Hammer size={16} aria-hidden />Let the bank be slow</Button>
        <Button look="plain" busy={send.isPending && !send.variables} disabled={send.isPending} onClick={() => send.mutate(false)}><Wrench size={16} aria-hidden />Send good requests</Button>
      </div>
        <p role="status" className="text-sm text-muted not-empty:mt-3">{send.isSuccess ? send.variables ? "Sent. An incident for payments is open now." : "Sent. The incident closes when the last five minutes are good." : ""}</p><Problem error={send.error} /></div>
    </Panel>
  );
}

export function Overview() {
  const me = useMe().data;
  const services = useLive<ServiceMap>("/services?range=1h");
  const monitors = useLive<Monitor[]>("/monitors");
  const incidents = useLive<Incident[]>("/incidents");
  const goals = useLive<Goal[]>("/goals");
  const intake = useLive<IntakeState>("/intake");
  const error = services.error ?? monitors.error ?? incidents.error;
  if (!services.data || !monitors.data || !incidents.data) return error ? <Problem error={error} /> : <Loading />;
  const open = incidents.data.filter((incident) => !incident.resolvedAt);
  const lights: Light[] = [
    ...services.data.services.map((service) => { const health = service.incidentId ? "bad" as const : service.requests ? "good" as const : "quiet" as const; return { id: `a${service.name}`, name: service.name, to: `/services/${encodeURIComponent(service.name)}`, state: health, text: health === "bad" ? `${share(service.errors, service.requests)} errors` : service.requests ? ms(service.p95Ms) : "quiet" }; }),
    ...monitors.data.map((monitor) => ({ id: `b${monitor.name}`, name: monitor.name, to: `/monitors/${monitor.id}`, state: monitor.isPaused || monitor.state === "Pending" ? "quiet" as const : monitor.state === "Down" ? "bad" as const : "good" as const, text: monitor.isPaused ? "paused" : monitor.state === "Down" ? "down" : monitor.state === "Up" ? "up" : "waiting" })),
  ];
  const bad = lights.filter((light) => light.state === "bad").length;
  const empty = lights.length === 0;
  return (
    <>
      <PageHead title="Overview">{empty ? "There is nothing to watch yet." : <p>{bad > 0 ? <span className="font-semibold text-down">{bad} of {lights.length} lights need attention.</span> : "Every light is on."} Requests of the last hour.</p>}</PageHead>
      {empty ? (
        <div className="grid grid-cols-1 gap-5 md:grid-cols-2">
          <Panel><div className="p-6"><ActivityStart title="Check a website or an API" text="Enter an address. The first check starts right away, and you hear about it when it stops." to="/monitors" action="Add a monitor" /></div></Panel>
          <Panel><div className="p-6"><ActivityStart title="Look inside your services" text="Programs with OpenTelemetry send their traces here. You only need a key and three settings." to="/connect" action="Connect a service" /></div></Panel>
        </div>
      ) : (
        <div className="space-y-6">
          <Coast lights={lights} />
          <div className="grid grid-cols-1 items-start gap-6 lg:grid-cols-[minmax(0,1.6fr)_minmax(0,1fr)]">
            <div className="space-y-6">
              <Panel title={open.length ? "Needs attention" : "Nothing is broken"} action={<Link to="/incidents" className="text-sm font-semibold text-accent underline underline-offset-4">All incidents</Link>}>
                {open.length ? <ul className="divide-y divide-line pt-3">{open.slice(0, 5).map((incident) => (
                  <li key={incident.id} className="relative flex gap-4 px-5 py-4 hover:bg-sunk/50"><TriangleAlert size={20} className="mt-0.5 shrink-0 text-down" aria-hidden />
                    <div className="min-w-0 flex-1"><p className="font-bold"><Link to={`/incidents/${incident.id}`} className="after:absolute after:inset-0">{incident.subject}</Link></p><p className="mt-0.5 text-sm text-muted">{incident.cause}</p><p className="mt-1.5 text-sm">{incident.assignee ? `${incident.assignee} takes care of it` : "Nobody has taken it yet"}</p></div>
                    <p className="shrink-0 text-right text-sm font-semibold">{duration(incident.startedAt, null)}<ArrowRight size={16} className="mt-2 ml-auto text-muted" aria-hidden /></p></li>
                ))}</ul> : <p className="px-5 pt-1 pb-6 text-muted">No incident is open. When something fails, it appears here with its cause.</p>}
              </Panel>
              {services.data.services.length > 0 && <Panel title="Services" note="Requests in the last hour, and how fast 95 of 100 were">
                <ul className="divide-y divide-line pt-3">{services.data.services.map((service) => (
                  <li key={service.name} className="relative grid grid-cols-[minmax(0,1fr)_5rem_4.5rem] items-center gap-4 px-5 py-2.5 text-sm hover:bg-sunk/50 sm:grid-cols-[minmax(0,1fr)_9rem_5rem_4.5rem]"><Link to={`/services/${encodeURIComponent(service.name)}`} className="truncate font-bold after:absolute after:inset-0">{service.name}</Link><span className="hidden sm:block"><Spark values={service.traffic} /></span><span className={`text-right tabular-nums ${healthOf(service) === "bad" ? "font-semibold text-down" : "text-muted"}`}>{share(service.errors, service.requests)}<span className="sr-only"> errors</span></span><span className="text-right font-semibold tabular-nums">{ms(service.p95Ms)}</span></li>
                ))}</ul>
              </Panel>}
            </div>
            <div className="space-y-6">
              {me?.isDemo && <DemoControls />}
              {intake.data && !intake.data.hasTraces && <Panel><div className="p-5"><ActivityStart title="Look inside your services" text="With OpenTelemetry, an incident leads you to the step that caused it." to="/connect" action="Connect a service" /></div></Panel>}
              {goals.data && goals.data.length > 0 && <Panel title="Goals" note="How much of the budget for errors is left"><ul className="space-y-4 p-5">{goals.data.map((goal) => <li key={goal.id}><div className="flex justify-between gap-3 text-sm"><Link to="/goals" className="truncate font-semibold hover:underline">{goal.name}</Link><span className={`tabular-nums ${goal.budgetLeft !== null && goal.budgetLeft < 0 ? "font-semibold text-down" : "text-muted"}`}>{goal.budgetLeft === null ? "no data" : goal.budgetLeft < 0 ? "missed" : `${Math.floor(goal.budgetLeft * 100)}%`}</span></div><Budget left={goal.budgetLeft} /></li>)}</ul></Panel>}
              {monitors.data.length > 0 && <Panel title="Monitors"><ul className="divide-y divide-line pt-3">{monitors.data.map((monitor) => <li key={monitor.id} className="relative flex items-center gap-3 px-5 py-2.5 text-sm hover:bg-sunk/50"><Link to={`/monitors/${monitor.id}`} className="min-w-0 truncate font-semibold after:absolute after:inset-0">{monitor.name}</Link><span className="ml-auto shrink-0 text-muted tabular-nums">{uptime(monitor.days)}</span><StateMark state={monitor.state} paused={monitor.isPaused} /></li>)}</ul></Panel>}
              {services.data.services.length > 0 && <p className="px-1 text-sm text-muted">{plural(services.data.services.length, "service")}, last heard from {ago(services.data.services.map((service) => service.lastSeenAt).sort().at(-1)!)}</p>}
            </div>
          </div>
        </div>
      )}
    </>
  );
}

export function Budget({ left }: { left: number | null }) {
  const part = left === null ? 0 : Math.max(0, Math.min(1, left));
  return <span aria-hidden className="mt-1.5 block h-2 overflow-hidden rounded-full bg-sunk"><span className={`grow block h-full rounded-full ${left !== null && left < 0.25 ? "bg-late" : "bg-up"}`} style={{ width: `${part * 100}%` }} /></span>;
}

const ActivityStart = ({ title, text, to, action }: { title: string; text: string; to: string; action: string }) => <><h2 className="text-lg font-bold">{title}</h2><p className="mt-1.5 mb-5 text-muted">{text}</p><Link to={to} className={buttonClass()}><Plug size={16} aria-hidden />{action}</Link></>;
