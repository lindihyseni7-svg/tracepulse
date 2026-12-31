import { useMutation, useQueryClient } from "@tanstack/react-query";
import { Pencil, Plus, Trash2 } from "lucide-react";
import { useState } from "react";
import { TimeChart } from "../components/time-chart";
import { Button, Choice, Confirm, Dialog, Empty, Field, Loading, PageHead, Panel, Problem } from "../components/ui";
import { api, fieldsOf, useLive } from "../lib/api";
import { count, ms, showDay } from "../lib/format";
import type { Goal, GoalSettings, Monitor, ServiceMap } from "../lib/types";
import { Budget } from "./overview";

/** What share of the budget is left after each day. */
function burnDown(goal: Goal) {
  const allowed = goal.total * (1 - goal.target / 100);
  let bad = 0;
  return goal.history.map((day) => { bad += day.bad; return { at: `${day.day}T00:00:00Z`, values: [allowed === 0 ? 0 : Math.max(0, 1 - bad / allowed) * 100] }; });
}

function pace(goal: Goal) {
  if (goal.budgetLeft === null) return "Nothing has been counted yet.";
  if (goal.budgetLeft < 0) return "More went wrong than the goal allows. New features can wait until this is stable again.";
  if (!goal.burnRate) return "Nothing went wrong in the last hour.";
  const days = (goal.budgetLeft * goal.days) / goal.burnRate;
  return goal.burnRate <= 1 ? "The last hour was within the goal." : `In the last hour, errors came ${goal.burnRate < 10 ? goal.burnRate.toFixed(1) : Math.round(goal.burnRate)} times faster than the goal allows. At this pace the budget is gone in ${days < 1 ? `${Math.max(1, Math.round(days * 24))} h` : `${Math.round(days)} days`}.`;
}

function GoalForm({ goal, monitors, services, onClose }: { goal?: Goal; monitors: Monitor[]; services: string[]; onClose: () => void }) {
  const client = useQueryClient();
  const [kind, setKind] = useState<GoalSettings["kind"]>(goal?.kind ?? "Available");
  const save = useMutation({ mutationFn: (values: GoalSettings) => api(goal ? `/goals/${goal.id}` : "/goals", goal ? "PUT" : "POST", values), onSuccess: async () => { await client.invalidateQueries(); onClose(); } });
  const wrong = fieldsOf(save.error);
  return (
    <Dialog title={goal ? "Change the goal" : "New goal"} onClose={onClose}>
      <form className="space-y-5" onSubmit={(event) => { event.preventDefault(); const form = new FormData(event.currentTarget); const [sort, id] = String(form.get("subject")).split(/:(.*)/s); save.mutate({ name: String(form.get("name")), kind, monitorId: sort === "monitor" ? id! : null, service: sort === "service" ? id! : null, withinMs: kind === "Fast" ? Number(form.get("within")) : null, target: Number(form.get("target")), days: Number(form.get("days")) }); }}>
        <Field label="Name" error={wrong.name}>{(props) => <input {...props} name="name" required maxLength={80} defaultValue={goal?.name} placeholder="Payments go through" />}</Field>
        <Field label="For" error={wrong.monitorId}>{(props) => <select {...props} name="subject" defaultValue={goal ? goal.service ? `service:${goal.service}` : `monitor:${goal.monitorId}` : undefined}>{services.length > 0 && <optgroup label="Services">{services.map((name) => <option key={name} value={`service:${name}`}>{name}</option>)}</optgroup>}{monitors.length > 0 && <optgroup label="Monitors">{monitors.map((monitor) => <option key={monitor.id} value={`monitor:${monitor.id}`}>{monitor.name}</option>)}</optgroup>}</select>}</Field>
        <div><p className="mb-1.5 text-sm font-semibold">What counts as good</p><Choice label="What counts as good" value={kind} options={[["Available", "It works"], ["Fast", "It works and is fast"]]} onChange={setKind} /></div>
        <div className="grid grid-cols-1 gap-5 sm:grid-cols-3">
          {kind === "Fast" && <Field label="Fast means" error={wrong.withinMs}>{(props) => <select {...props} name="within" defaultValue={goal?.withinMs ?? 500}>{[50, 100, 250, 500, 1000, 2500, 5000].map((value) => <option key={value} value={value}>{ms(value)}</option>)}</select>}</Field>}
          <Field label="Goal in percent" error={wrong.target}>{(props) => <input {...props} name="target" type="number" min={50} max={99.99} step={0.01} required defaultValue={goal?.target ?? 99.5} />}</Field>
          <Field label="In the last">{(props) => <select {...props} name="days" defaultValue={goal?.days ?? 30}><option value={7}>7 days</option><option value={30}>30 days</option></select>}</Field>
        </div>
        <Problem error={save.error} /><div className="flex justify-end gap-2"><Button look="plain" onClick={onClose}>Cancel</Button><Button type="submit" busy={save.isPending}>Save goal</Button></div>
      </form>
    </Dialog>
  );
}

export function Goals() {
  const client = useQueryClient();
  const goals = useLive<Goal[]>("/goals");
  const monitors = useLive<Monitor[]>("/monitors");
  const services = useLive<ServiceMap>("/services?range=3d");
  const [form, setForm] = useState<{ goal?: Goal } | null>(null);
  const [leaving, setLeaving] = useState<Goal | null>(null);
  const remove = useMutation({ mutationFn: (id: string) => api(`/goals/${id}`, "DELETE"), onSuccess: async () => { await client.invalidateQueries(); setLeaving(null); } });
  if (!goals.data || !monitors.data || !services.data) return goals.error ?? monitors.error ?? services.error ? <Problem error={goals.error ?? monitors.error ?? services.error} /> : <Loading />;
  const names = services.data.services.map((service) => service.name);
  const nothing = names.length + monitors.data.length === 0;
  const add = <Button disabled={nothing} onClick={() => setForm({})}><Plus size={17} aria-hidden />New goal</Button>;
  return (
    <>
      <PageHead title="Goals" action={goals.data.length > 0 && add}>A goal says how much may go wrong. What is left of it tells you when to be careful.</PageHead>
      {goals.data.length === 0 ? <Empty title="No goal yet" action={add}>{nothing ? "Add a monitor or connect a service first." : "For example: 99.5% of the payments in 30 days go through."}</Empty> : (
        <ul className="grid grid-cols-1 gap-6 xl:grid-cols-2">{goals.data.map((goal) => { const allowed = goal.total * (1 - goal.target / 100), points = burnDown(goal), missed = goal.budgetLeft !== null && goal.budgetLeft < 0; return (
          <li key={goal.id}><Panel className="h-full"><div className="p-5">
            <div className="flex items-start justify-between gap-3"><div className="min-w-0"><h2 className="text-lg font-bold">{goal.name}</h2><p className="text-sm text-muted">{goal.target}% of {goal.service ?? goal.monitorName} {goal.kind === "Fast" ? `within ${ms(goal.withinMs)}` : "without a failure"}, {goal.days} days</p></div><div className="flex"><button type="button" aria-label={`Change ${goal.name}`} onClick={() => setForm({ goal })} className="grid size-9 place-items-center rounded-lg text-muted hover:bg-sunk"><Pencil size={16} aria-hidden /></button><button type="button" aria-label={`Delete ${goal.name}`} onClick={() => setLeaving(goal)} className="grid size-9 place-items-center rounded-lg text-muted hover:bg-sunk"><Trash2 size={16} aria-hidden /></button></div></div>
            <p className="mt-4 flex items-baseline gap-2"><span className={`text-4xl font-extrabold tabular-nums ${missed ? "text-down" : ""}`}>{goal.total === 0 ? "–" : `${(Math.floor((1 - goal.bad / goal.total) * 10_000) / 100).toFixed(2)}%`}</span><span className="text-sm text-muted">good so far</span></p>
            <div className="mt-4 flex justify-between text-sm"><span className="font-semibold">{missed ? "The budget is used up" : goal.budgetLeft === null ? "No data" : `${Math.floor(goal.budgetLeft * 100)}% of the budget is left`}</span><span className="text-muted tabular-nums">{count(goal.bad)} of {count(Math.floor(allowed))} allowed</span></div><Budget left={goal.budgetLeft} />
            <p className={`mt-3 text-sm ${missed || (goal.burnRate ?? 0) > 1 ? "text-late" : "text-muted"}`}>{pace(goal)}</p>
            {points.length > 1 && <div className="mt-4"><TimeChart label={`Budget left for ${goal.name}`} kind="lines" height={130} from={points[0]!.at} to={points.at(-1)!.at} bucketSeconds={86_400} points={points} show={(value) => `${Math.round(value)}%`} series={[{ name: "Budget left", fill: "fill-p95", stroke: "stroke-p95", background: "bg-p95" }]} /><p className="text-xs text-muted">Budget that was left after each day, since {showDay(points[0]!.at)}</p></div>}
          </div></Panel></li>
        ); })}</ul>
      )}
      {form && <GoalForm goal={form.goal} monitors={monitors.data} services={names} onClose={() => setForm(null)} />}
      {leaving && <Confirm title={`Delete ${leaving.name}?`} text="Only the goal is deleted. What was measured stays." action="Delete goal" busy={remove.isPending} error={remove.error} onYes={() => remove.mutate(leaving.id)} onClose={() => setLeaving(null)} />}
    </>
  );
}
