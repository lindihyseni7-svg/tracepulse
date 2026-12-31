import { useMutation, useQueryClient } from "@tanstack/react-query";
import { Plus } from "lucide-react";
import { useState } from "react";
import { Button, Dialog, Empty, Field, Loading, PageHead, Panel, Problem } from "../components/ui";
import { api, fieldsOf, useLive } from "../lib/api";
import { duration, showTime } from "../lib/format";
import type { Monitor, Work } from "../lib/types";

/** What a field for date and time expects, in the time of the browser. */
const local = (time: number) => new Date(time - new Date(time).getTimezoneOffset() * 60_000).toISOString().slice(0, 16);

function WorkForm({ monitors, now, onClose }: { monitors: Monitor[]; now: number; onClose: () => void }) {
  const client = useQueryClient();
  const save = useMutation({ mutationFn: (values: object) => api("/maintenance", "POST", values), onSuccess: async () => { await client.invalidateQueries(); onClose(); } });
  const wrong = fieldsOf(save.error);
  return (
    <Dialog title="Plan work" onClose={onClose}>
      <form className="space-y-5" onSubmit={(event) => { event.preventDefault(); const form = new FormData(event.currentTarget); save.mutate({ title: form.get("title"), startsAt: new Date(String(form.get("start"))).toISOString(), endsAt: new Date(String(form.get("end"))).toISOString(), monitorIds: form.getAll("monitor") }); }}>
        <Field label="What will be done" hint="Visitors of a status page can read it." error={wrong.title}>{(props) => <input {...props} name="title" required maxLength={120} placeholder="Move the shop to a new database" />}</Field>
        <div className="grid grid-cols-1 gap-5 sm:grid-cols-2"><Field label="From" error={wrong.startsAt}>{(props) => <input {...props} name="start" type="datetime-local" required defaultValue={local(now)} />}</Field><Field label="Until" error={wrong.endsAt}>{(props) => <input {...props} name="end" type="datetime-local" required defaultValue={local(now + 3_600_000)} />}</Field></div>
        {monitors.length > 0 && <fieldset><legend className="text-sm font-semibold">Only for these monitors</legend><p className="mb-2 text-sm text-muted">Without a choice, it is for all monitors and services.</p>{monitors.map((monitor) => <label key={monitor.id} className="flex cursor-pointer items-center gap-3 rounded-lg px-2 py-2 text-sm hover:bg-sunk"><input type="checkbox" name="monitor" value={monitor.id} className="size-4 accent-accent" />{monitor.name}</label>)}</fieldset>}
        <Problem error={save.error} /><div className="flex justify-end gap-2"><Button look="plain" onClick={onClose}>Cancel</Button><Button type="submit" busy={save.isPending}>Plan it</Button></div>
      </form>
    </Dialog>
  );
}

export function MaintenancePage() {
  const client = useQueryClient();
  const works = useLive<Work[]>("/maintenance");
  const monitors = useLive<Monitor[]>("/monitors");
  const [opened, setOpened] = useState<number | null>(null);
  const end = useMutation({ mutationFn: (id: string) => api(`/maintenance/${id}`, "DELETE"), onSettled: () => client.invalidateQueries() });
  if (!works.data || !monitors.data) return works.error ?? monitors.error ? <Problem error={works.error ?? monitors.error} /> : <Loading />;
  const now = works.dataUpdatedAt;
  const add = <Button onClick={() => setOpened(Date.now())}><Plus size={17} aria-hidden />Plan work</Button>;
  const nameOf = (id: string) => monitors.data.find((monitor) => monitor.id === id)?.name;
  return (
    <>
      <PageHead title="Planned work" action={works.data.length > 0 && add}>During this time, failed checks open no incident, send no alert and don't count against the uptime.</PageHead>
      <Problem error={end.error} />
      {works.data.length === 0 ? <Empty title="Nothing is planned" action={add}>Before you restart or move something, plan it here. Nobody gets woken up for it.</Empty> : <Panel><ul className="divide-y divide-line">{works.data.map((work) => {
        const isOver = Date.parse(work.endsAt) <= now, isRunning = !isOver && Date.parse(work.startsAt) <= now;
        return <li key={work.id} className="flex flex-wrap items-center gap-x-5 gap-y-3 p-5"><div className="min-w-0 flex-1 basis-64"><h2 className="font-bold">{work.title}</h2><p className="text-sm text-muted">{showTime(work.startsAt)} to {showTime(work.endsAt)}, {duration(work.startsAt, work.endsAt)}</p><p className="mt-1 text-sm">{work.monitorIds.length ? work.monitorIds.map(nameOf).filter(Boolean).join(", ") : "Everything"}</p></div><span className={`rounded-full px-3 py-1 text-xs font-bold ${isRunning ? "bg-late-soft text-late" : "bg-sunk text-muted"}`}>{isRunning ? "Going on now" : isOver ? "Done" : "Planned"}</span>{!isOver && <Button look="plain" busy={end.isPending && end.variables === work.id} onClick={() => end.mutate(work.id)}>{isRunning ? "End now" : "Cancel it"}</Button>}</li>;
      })}</ul></Panel>}
      {opened !== null && <WorkForm monitors={monitors.data} now={opened} onClose={() => setOpened(null)} />}
    </>
  );
}
