import { useMutation, useQueryClient } from "@tanstack/react-query";
import { ExternalLink, Pencil, Plus, Trash2 } from "lucide-react";
import { useState } from "react";
import { Link } from "react-router";
import { Button, buttonClass, Confirm, Copy, Dialog, Empty, Field, Loading, PageHead, Problem } from "../components/ui";
import { api, fieldsOf, useLive, useMe } from "../lib/api";
import type { Monitor, StatusPage, StatusPageSettings } from "../lib/types";

const toSlug = (title: string) => title.toLowerCase().normalize("NFD").replace(/[\u0300-\u036f]/g, "").replace(/[^a-z0-9]+/g, "-").replace(/^-+|-+$/g, "").slice(0, 50);

function PageForm({ page, monitors, onClose }: { page?: StatusPage; monitors: Monitor[]; onClose: () => void }) {
  const client = useQueryClient();
  const [title, setTitle] = useState(page?.title ?? "");
  const [slug, setSlug] = useState(page?.slug ?? null);
  const save = useMutation({ mutationFn: (values: StatusPageSettings) => (page ? api(`/status-pages/${page.id}`, "PUT", values) : api("/status-pages", "POST", values)), onSuccess: async () => { await client.invalidateQueries(); onClose(); } });
  const wrong = fieldsOf(save.error);
  return (
    <Dialog title={page ? "Change the page" : "New status page"} onClose={onClose}>
      <form className="space-y-5" onSubmit={(event) => { event.preventDefault(); const form = new FormData(event.currentTarget); save.mutate({ title, slug: slug ?? toSlug(title), description: String(form.get("description")) || null, monitorIds: form.getAll("monitor").map(String) }); }}>
        <Field label="Title" error={wrong.title}>{(props) => <input {...props} required maxLength={80} value={title} onChange={(event) => setTitle(event.target.value)} placeholder="Dardania Shop status" />}</Field>
        <Field label="Address" hint={`${window.location.host}/status/${slug ?? (toSlug(title) || "…")}`} error={wrong.slug}>{(props) => <input {...props} required minLength={3} maxLength={50} value={slug ?? toSlug(title)} onChange={(event) => setSlug(event.target.value)} placeholder="dardania-shop" />}</Field>
        <Field label="Description (optional)" error={wrong.description}>{(props) => <input {...props} name="description" maxLength={300} defaultValue={page?.description ?? ""} placeholder="The state of our shop and its payments" />}</Field>
        <fieldset><legend className="mb-2 text-sm font-semibold">What it shows</legend>
          <div className="space-y-1">{monitors.map((monitor) => <label key={monitor.id} className="flex cursor-pointer items-center gap-3 rounded-lg px-2 py-2 text-sm hover:bg-sunk"><input type="checkbox" name="monitor" value={monitor.id} defaultChecked={page ? page.monitorIds.includes(monitor.id) : true} className="size-4 accent-accent" />{monitor.name}</label>)}</div>
          {wrong.monitorIds && <p className="mt-1 text-sm text-down">{wrong.monitorIds}</p>}
          <p className="mt-2 text-sm text-muted">Visitors see these names, but not the addresses.</p>
        </fieldset>
        <Problem error={save.error} />
        <div className="flex justify-end gap-2"><Button look="plain" onClick={onClose}>Cancel</Button><Button type="submit" busy={save.isPending}>{page ? "Save" : "Publish"}</Button></div>
      </form>
    </Dialog>
  );
}

export function StatusPages() {
  const client = useQueryClient();
  const pages = useLive<StatusPage[]>("/status-pages");
  const monitors = useLive<Monitor[]>("/monitors");
  const [form, setForm] = useState<{ page?: StatusPage } | null>(null);
  const [leaving, setLeaving] = useState<StatusPage | null>(null);
  const remove = useMutation({ mutationFn: (id: string) => api(`/status-pages/${id}`, "DELETE"), onSuccess: async () => { await client.invalidateQueries(); setLeaving(null); } });
  const role = useMe().data?.role;
  if (!pages.data || !monitors.data) return pages.error || monitors.error ? <Problem error={pages.error ?? monitors.error} /> : <Loading />;
  const canChange = role !== "Viewer";
  const add = !canChange ? null : monitors.data.length > 0 ? <Button onClick={() => setForm({})}><Plus size={17} aria-hidden />New status page</Button> : <Link to="/monitors" className={buttonClass()}>Add a monitor first</Link>;
  return (
    <>
      <PageHead title="Status pages" action={pages.data.length > 0 && add}>Public pages that tell your customers what works.</PageHead>
      {pages.data.length === 0 ? <Empty title="No page yet" action={add}>Choose some monitors and share one link. Your customers see the state without asking you.</Empty> : (
        <ul className="space-y-3">{pages.data.map((page) => (
          <li key={page.id} className="flex flex-wrap items-center justify-between gap-4 rounded-xl border border-line bg-panel p-5">
            <div className="min-w-0"><h2 className="font-bold">{page.title}</h2><p className="truncate text-sm text-muted">/status/{page.slug}, {page.monitorIds.length} {page.monitorIds.length === 1 ? "monitor" : "monitors"}</p><p className="mt-3 flex flex-wrap items-center gap-2"><img src={`/badge/${page.slug}.svg`} alt={`Badge of ${page.title}`} height={20} className="h-5" /><Copy text={`[![Status](${window.location.origin}/badge/${page.slug}.svg)](${window.location.origin}/status/${page.slug})`} label="Copy the badge for a README" /></p></div>
            <div className="flex flex-wrap gap-2"><a href={`/status/${page.slug}`} target="_blank" rel="noreferrer" className={buttonClass("plain")}><ExternalLink size={16} aria-hidden />Open</a>{canChange && <><Button look="plain" onClick={() => setForm({ page })}><Pencil size={16} aria-hidden />Change</Button><Button look="danger" onClick={() => setLeaving(page)}><Trash2 size={16} aria-hidden />Delete</Button></>}</div>
          </li>
        ))}</ul>
      )}
      {form && <PageForm page={form.page} monitors={monitors.data} onClose={() => setForm(null)} />}
      {leaving && <Confirm title={`Delete ${leaving.title}?`} text="The link stops working for everybody. Your monitors stay." action="Delete page" busy={remove.isPending} error={remove.error} onYes={() => remove.mutate(leaving.id)} onClose={() => setLeaving(null)} />}
    </>
  );
}
