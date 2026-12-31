import { useMutation, useQueryClient } from "@tanstack/react-query";
import { Pencil, UserPlus } from "lucide-react";
import { useState } from "react";
import { Button, Confirm, Copy, Dialog, Field, Loading, PageHead, Panel, Problem } from "../components/ui";
import { api, useLive, useMe } from "../lib/api";
import { showTime } from "../lib/format";
import type { Role, Team } from "../lib/types";

const roles: [Role, string][] = [["Viewer", "can look at everything"], ["Responder", "can also change things and handle incidents"], ["Owner", "can also manage people, keys and alerts"]];

function Invite({ onClose }: { onClose: () => void }) {
  const make = useMutation({ mutationFn: (role: string) => api<{ path: string }>("/team/invites", "POST", { role }) });
  const link = make.data && window.location.origin + make.data.path;
  return (
    <Dialog title="Invite somebody" onClose={onClose}>{link ? <div className="space-y-4"><p>Send this link to one person. It works once, for 3 days.</p><p className="rounded-lg bg-sunk p-3 font-mono text-sm break-all">{link}</p><div className="flex justify-end gap-2"><Copy text={link} label="Copy the link" /><Button onClick={onClose}>Done</Button></div></div> : (
      <form className="space-y-5" onSubmit={(event) => { event.preventDefault(); make.mutate(String(new FormData(event.currentTarget).get("role"))); }}>
        <fieldset><legend className="mb-2 text-sm font-semibold">This person</legend>{roles.map(([role, text]) => <label key={role} className="flex cursor-pointer items-start gap-3 rounded-lg px-2 py-2 hover:bg-sunk"><input type="radio" name="role" value={role} defaultChecked={role === "Responder"} className="mt-1 size-4 accent-accent" /><span className="text-sm"><strong>{role}</strong> {text}</span></label>)}</fieldset>
        <Problem error={make.error} /><div className="flex justify-end gap-2"><Button look="plain" onClick={onClose}>Cancel</Button><Button type="submit" busy={make.isPending}>Make a link</Button></div>
      </form>
    )}</Dialog>
  );
}

export function TeamPage() {
  const client = useQueryClient();
  const me = useMe().data;
  const team = useLive<Team>("/team");
  const [open, setOpen] = useState<"invite" | "name" | null>(null);
  const [leaving, setLeaving] = useState<Team["members"][number] | null>(null);
  const change = useMutation({ mutationFn: ({ path, method, body }: { path: string; method: string; body?: object }) => api(`/team${path}`, method, body), onSettled: () => client.invalidateQueries(), onSuccess: () => { setOpen(null); setLeaving(null); } });
  if (!team.data || !me) return team.error ? <Problem error={team.error} /> : <Loading />;
  const isOwner = me.role === "Owner";
  return (
    <>
      <PageHead title={team.data.name} action={isOwner && <><Button look="plain" onClick={() => setOpen("name")}><Pencil size={16} aria-hidden />Rename</Button>{!me.isDemo && <Button onClick={() => setOpen("invite")}><UserPlus size={16} aria-hidden />Invite</Button>}</>}>Everybody in the team sees the same monitors, services and incidents.</PageHead>
      <div className="space-y-6">
        <Problem error={change.error} />
        <Panel title="People"><ul className="divide-y divide-line pt-3">{team.data.members.map((person) => (
          <li key={person.id} className="flex flex-wrap items-center gap-3 px-5 py-3"><span aria-hidden className="grid size-9 place-items-center rounded-full bg-sunk text-sm font-bold">{person.name.slice(0, 1).toUpperCase()}</span><div className="min-w-0"><p className="font-semibold">{person.name}{person.id === me.id && <span className="font-normal text-muted"> (you)</span>}</p>{person.email && <p className="truncate text-sm text-muted">{person.email}</p>}</div>
            <div className="ml-auto flex items-center gap-2">{isOwner && !me.isDemo ? <select aria-label={`Role of ${person.name}`} value={person.role} disabled={change.isPending} onChange={(event) => change.mutate({ path: `/members/${person.id}`, method: "PUT", body: { role: event.target.value } })} className="min-h-10 rounded-lg border border-line bg-panel px-3 text-sm">{roles.map(([role]) => <option key={role}>{role}</option>)}</select> : <span className="text-sm text-muted">{person.role}</span>}{isOwner && person.id !== me.id && <Button look="danger" onClick={() => setLeaving(person)}>Remove</Button>}</div></li>
        ))}</ul></Panel>
        <Panel title="What was changed" note="The last 50 changes. Entries stay for 90 days and nobody can edit them.">{team.data.audit.length === 0 ? <p className="px-5 pt-2 pb-6 text-muted">Nothing yet.</p> : <ul className="divide-y divide-line pt-3">{team.data.audit.map((entry, index) => <li key={index} className="flex flex-wrap justify-between gap-x-6 gap-y-1 px-5 py-2.5 text-sm"><span className="min-w-0 break-words"><strong>{entry.who}</strong> {entry.text.charAt(0).toLowerCase() + entry.text.slice(1)}</span><time dateTime={entry.at} className="text-muted">{showTime(entry.at)}</time></li>)}</ul>}</Panel>
      </div>
      {open === "invite" && <Invite onClose={() => setOpen(null)} />}
      {open === "name" && <Dialog title="Rename the team" onClose={() => setOpen(null)}><form className="space-y-5" onSubmit={(event) => { event.preventDefault(); change.mutate({ path: "", method: "PUT", body: { name: String(new FormData(event.currentTarget).get("name")) } }); }}><Field label="Name">{(props) => <input {...props} name="name" required maxLength={80} defaultValue={team.data.name} />}</Field><div className="flex justify-end gap-2"><Button look="plain" onClick={() => setOpen(null)}>Cancel</Button><Button type="submit" busy={change.isPending}>Save</Button></div></form></Dialog>}
      {leaving && <Confirm title={`Remove ${leaving.name}?`} text="The account of this person is deleted. What they did stays in the history." action="Remove" busy={change.isPending} error={change.error} onYes={() => change.mutate({ path: `/members/${leaving.id}`, method: "DELETE" })} onClose={() => setLeaving(null)} />}
    </>
  );
}
