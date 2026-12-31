import { useMutation, useQueryClient } from "@tanstack/react-query";
import { ArrowLeft, Bell, CircleAlert, CircleCheck, Hand, MessageSquare, Rocket, UserRound } from "lucide-react";
import { useState, type ReactNode } from "react";
import { Link, useParams } from "react-router";
import { IncidentList } from "../components/incident-list";
import { RequestPath } from "../components/request-path";
import { Button, buttonClass, Dialog, Field, Loading, PageHead, Panel, Problem } from "../components/ui";
import { api, useLive, useMe } from "../lib/api";
import { duration, showTime } from "../lib/format";
import type { Incident, IncidentDetail, Team } from "../lib/types";

export function Incidents() {
  const list = useLive<Incident[]>("/incidents");
  const open = list.data?.filter((item) => !item.resolvedAt) ?? [];
  return (
    <>
      <PageHead title="Incidents">A monitor needs two failed checks in a row. A service needs too many failed or slow requests in five minutes.</PageHead>
      {!list.data ? list.error ? <Problem error={list.error} /> : <Loading /> : <div className="space-y-6">
        {open.length > 0 && <Panel title="Open now" className="border-down/50"><IncidentList items={open} empty="" /></Panel>}
        <Panel title="Before"><IncidentList items={list.data.filter((item) => item.resolvedAt)} empty="Nothing went down so far." /></Panel>
      </div>}
    </>
  );
}

const steps = { Opened: [CircleAlert, "text-down", "Opened"], Alerted: [Bell, "text-muted", "Alert sent"], Acknowledged: [Hand, "text-late", "Taken"], Assigned: [UserRound, "text-muted", "Given to"], Note: [MessageSquare, "text-muted", "Note"], Changed: [MessageSquare, "text-muted", "Changed"], Resolved: [CircleCheck, "text-up", "Closed"] } as const;

export function IncidentPage() {
  const { id = "" } = useParams();
  const client = useQueryClient();
  const me = useMe().data;
  const data = useLive<IncidentDetail>(`/incidents/${id}`);
  const team = useLive<Team>("/team").data;
  const [closing, setClosing] = useState(false);
  const act = useMutation({ mutationFn: ({ path, body }: { path: string; body?: object }) => api(`/incidents/${id}/${path}`, "POST", body), onSuccess: async () => { await client.invalidateQueries(); setClosing(false); } });
  const back = <Link to="/incidents" className="mb-3 inline-flex items-center gap-1.5 text-sm font-semibold text-muted hover:text-ink"><ArrowLeft size={16} aria-hidden />All incidents</Link>;
  if (data.isPending) return <Loading />;
  if (!data.data) return <><PageHead title="Incident" above={back} /><Problem error={data.error} /></>;
  const { incident, assigneeId, suspects, affected, releases, checks, alerts } = data.data;
  const [first, ...others] = suspects;
  const canChange = me?.role !== "Viewer";
  const release = first && releases.find((item) => item.service === first.service);
  return (
    <>
      <PageHead title={incident.resolvedAt ? `${incident.subject} was broken` : incident.monitorId ? `${incident.subject} is down` : `${incident.subject} has a problem`} above={back} action={!incident.resolvedAt && canChange && <>
        {!incident.acknowledgedAt && <Button busy={act.isPending && act.variables.path === "acknowledge"} onClick={() => act.mutate({ path: "acknowledge" })}><Hand size={16} aria-hidden />I take care of it</Button>}
        <Button look="plain" onClick={() => setClosing(true)}><CircleCheck size={16} aria-hidden />Close by hand</Button>
      </>}>
        <p>{incident.resolvedAt ? <>It took <strong className="text-ink">{duration(incident.startedAt, incident.resolvedAt)}</strong>, from {showTime(incident.startedAt)} to {showTime(incident.resolvedAt)}.</> : <>For <strong className="text-down">{duration(incident.startedAt, null)}</strong>, since {showTime(incident.startedAt)}.</>}</p>
      </PageHead>
      <div className="space-y-6">
        <Problem error={act.error} />
        <p className="rounded-xl bg-down-soft px-5 py-4 font-semibold break-words text-down">{incident.cause}</p>
        {first ? (
          <Panel title={`It begins in ${first.service}`} note={`Found in ${first.traces} of ${first.ofTraces} failed requests: the first failed step that has no failed step below it.`} action={<Link to={`/traces/${first.traceId}`} className={buttonClass("plain")}>Open this request</Link>}>
            <div className="space-y-4 p-5"><RequestPath path={first.path} />
              <p className="text-sm"><span className="font-semibold">{first.name}</span>: {first.error}</p>
              {release && <p className="flex items-start gap-2.5 rounded-lg bg-late-soft px-4 py-3 text-sm text-late"><Rocket size={18} className="shrink-0" aria-hidden /><span><strong>{release.service} {release.version}</strong> was seen for the first time {Date.parse(release.firstSeenAt) < Date.parse(incident.startedAt) ? `${duration(release.firstSeenAt, incident.startedAt)} before this began` : `${duration(incident.startedAt, release.firstSeenAt)} after this began`}. That is not a proof, but a good place to look first.</span></p>}
              {others.length > 0 && <details className="text-sm"><summary className="w-fit font-semibold text-muted hover:text-ink">Other places where requests failed</summary><ul className="mt-2 space-y-1.5">{others.map((item) => <li key={item.traceId}><Link to={`/traces/${item.traceId}`} className="font-semibold underline underline-offset-4">{item.service}, {item.name}</Link> in {item.traces} of {item.ofTraces}: {item.error}</li>)}</ul></details>}
            </div>
          </Panel>
        ) : incident.monitorId && !incident.service ? <p className="rounded-xl border border-dashed border-muted/50 px-5 py-4 text-sm text-muted">Tell <Link to={`/monitors/${incident.monitorId}`} className="font-semibold text-ink underline underline-offset-4">this monitor</Link> which service answers there, and an incident shows the step inside that caused it.</p> : null}
        <div className="grid grid-cols-1 items-start gap-6 lg:grid-cols-[minmax(0,1.5fr)_minmax(0,1fr)]">
          <Panel title="What happened">
            <ol className="px-5 pt-4 pb-5">{data.data.steps.map((step, index) => { const [Icon, tone, word] = steps[step.step]; return (
              <li key={index} className="relative flex gap-4 pb-5 last:pb-0"><span className={`z-10 grid size-8 shrink-0 place-items-center rounded-full border border-line bg-panel ${tone}`}><Icon size={16} aria-hidden /></span>{index < data.data.steps.length - 1 && <span className="absolute top-8 bottom-0 left-4 w-px bg-line" aria-hidden />}
                <div className="min-w-0 flex-1 pt-1 text-sm"><p><strong>{word}{step.step === "Assigned" && ` ${step.text}`}</strong>{step.who && ` by ${step.who}`}<span className="ml-2 text-muted">{showTime(step.at)}</span></p>{step.text && step.step !== "Assigned" && <p className="mt-0.5 break-words whitespace-pre-wrap text-muted">{step.text}</p>}</div></li>
            ); })}</ol>
            {canChange && <form className="flex gap-2 border-t border-line p-4" onSubmit={(event) => { event.preventDefault(); const form = event.currentTarget; act.mutate({ path: "notes", body: { text: String(new FormData(form).get("text")) } }, { onSuccess: () => form.reset() }); }}><input name="text" required maxLength={1000} aria-label="Note" placeholder="What did you find out?" className="min-h-10 min-w-0 flex-1 rounded-lg border border-line bg-panel px-3 text-sm placeholder:text-muted" /><Button look="plain" type="submit" busy={act.isPending && act.variables.path === "notes"}>Add note</Button></form>}
          </Panel>
          <div className="space-y-6">
            <Panel title="Who takes care"><div className="p-5">{canChange && !incident.resolvedAt ? <Field label="Person">{(props) => <select {...props} value={assigneeId ?? ""} onChange={(event) => act.mutate({ path: "assign", body: { userId: event.target.value || null } })}><option value="">Nobody yet</option>{team?.members.map((person) => <option key={person.id} value={person.id}>{person.name}</option>)}</select>}</Field> : <p className="font-semibold">{incident.assignee ?? "Nobody"}</p>}</div></Panel>
            {affected.length > 0 && <Panel title="Who feels it" note="Services whose requests failed in this time"><ul className="divide-y divide-line pt-3">{affected.map((item) => <li key={item.service} className="flex justify-between gap-3 px-5 py-2.5 text-sm"><Link to={`/services/${encodeURIComponent(item.service)}`} className="font-semibold hover:underline">{item.service}</Link><span className="text-muted tabular-nums">{item.errors} of {item.requests} failed</span></li>)}</ul></Panel>}
            {checks.length > 0 && <Panel title="Failed checks"><ul className="divide-y divide-line pt-3">{checks.map((check) => <li key={check.checkedAt} className="flex justify-between gap-3 px-5 py-2.5 text-sm"><span className="min-w-0 break-words">{check.error}<span className="block text-xs text-muted">{showTime(check.checkedAt)}</span></span>{check.traceId && <Link to={`/traces/${check.traceId}`} className="font-semibold text-accent underline underline-offset-4">Trace</Link>}</li>)}</ul></Panel>}
            {alerts.length > 0 && <Panel title="Alerts"><ul className="divide-y divide-line pt-3">{alerts.map((alert, index) => <li key={index} className="flex justify-between gap-3 px-5 py-2.5 text-sm"><span className="font-semibold">{alert.channel}, {alert.recovered ? "works again" : "broken"}</span><AlertState alert={alert} /></li>)}</ul></Panel>}
          </div>
        </div>
      </div>
      {closing && <Dialog title="Close this incident?" onClose={() => setClosing(false)}><form className="space-y-5" onSubmit={(event) => { event.preventDefault(); act.mutate({ path: "resolve", body: { text: String(new FormData(event.currentTarget).get("text")) || null } }); }}><p className="text-muted">Normally it closes by itself. When the problem is still there, a new incident opens.</p><Field label="What was it? (optional)">{(props) => <textarea {...props} name="text" rows={3} maxLength={1000} placeholder="The bank had a problem, and we raised the time limit." />}</Field><Problem error={act.error} /><div className="flex justify-end gap-2"><Button look="plain" onClick={() => setClosing(false)}>Keep it open</Button><Button type="submit" busy={act.isPending}>Close incident</Button></div></form></Dialog>}
    </>
  );
}

const AlertState = ({ alert }: { alert: IncidentDetail["alerts"][number] }): ReactNode => <span className="text-right text-muted">{alert.sentAt ? `sent ${showTime(alert.sentAt)}` : alert.nextAttemptAt ? "waiting" : "given up"}{alert.lastError && !alert.sentAt && <span className="block text-xs text-down">{alert.lastError}</span>}</span>;
