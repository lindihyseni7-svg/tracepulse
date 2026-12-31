import { useMutation, useQueryClient } from "@tanstack/react-query";
import { Activity, BadgeCheck, FlaskConical, HeartPulse, Signpost } from "lucide-react";
import { useState } from "react";
import { useNavigate } from "react-router";
import { Button, Dialog, Field, Problem } from "../components/ui";
import { api, fieldsOf, useLive } from "../lib/api";
import { intervals } from "../lib/format";
import type { CollectionRow, Kind, Monitor, MonitorSettings, ServiceMap } from "../lib/types";

export const kinds = {
  Http: { icon: Activity, name: "Website or API", text: "Calls an address and reads the answer" },
  Heartbeat: { icon: HeartPulse, name: "Job", text: "Your backup or script reports by itself" },
  Certificate: { icon: BadgeCheck, name: "Certificate", text: "Warns before it ends" },
  Dns: { icon: Signpost, name: "DNS", text: "Looks if a name leads to the right place" },
  Tests: { icon: FlaskConical, name: "API tests", text: "Runs your requests in a row" },
} as const satisfies Record<Kind, object>;

export function MonitorForm({ monitor, onClose }: { monitor?: Monitor; onClose: () => void }) {
  const client = useQueryClient();
  const navigate = useNavigate();
  const [kind, setKind] = useState<Kind>(monitor?.kind ?? "Http");
  const [method, setMethod] = useState(monitor?.method ?? "GET");
  const tests = useLive<CollectionRow[]>(kind === "Tests" ? "/collections" : null).data ?? [];
  const services = useLive<ServiceMap>("/services?range=3d").data?.services ?? [];
  const save = useMutation({
    mutationFn: (values: MonitorSettings) => (monitor ? api<null>(`/monitors/${monitor.id}`, "PUT", values) : api<{ id: string }>("/monitors", "POST", values)),
    onSuccess: async (made) => { await client.invalidateQueries(); onClose(); if (made) void navigate(`/monitors/${made.id}`); },
  });
  const wrong = fieldsOf(save.error);
  const often = kind === "Tests" ? intervals.filter(([value]) => value >= 300) : intervals;
  const usual = { Http: 300, Dns: 900, Certificate: 21_600, Heartbeat: 86_400, Tests: 900 }[kind];
  return (
    <Dialog title={monitor ? "Change the monitor" : "New monitor"} onClose={onClose}>
      <form className="space-y-5" onSubmit={(event) => {
        event.preventDefault();
        const form = new FormData(event.currentTarget);
        const text = (name: string) => String(form.get(name) ?? "").trim();
        save.mutate({
          kind, name: text("name"), url: text("url"), method, intervalSeconds: Number(text("interval")), timeoutSeconds: Number(text("timeout")) || 10, expectedStatus: kind === "Http" && text("status") ? Number(text("status")) : null, keyword: text("keyword") || null,
          service: text("service") || null, recordType: kind === "Dns" ? text("record") : null, warnDays: Number(text("warn")) || 14, graceSeconds: Number(text("grace")) || 300, collectionId: kind === "Tests" ? text("tests") || null : null,
        });
      }}>
        {!monitor && <fieldset><legend className="mb-2 text-sm font-semibold">What to watch</legend><div className="grid grid-cols-1 gap-2 sm:grid-cols-2">{(Object.keys(kinds) as Kind[]).map((key) => { const { icon: Icon, name, text } = kinds[key]; return <label key={key} className="flex cursor-pointer items-start gap-3 rounded-lg border border-line p-3 has-checked:border-accent has-checked:bg-sunk has-focus-visible:outline-2 has-focus-visible:outline-accent"><input type="radio" name="kind" value={key} checked={kind === key} onChange={() => { setKind(key); save.reset(); }} className="sr-only" /><Icon size={18} className="mt-0.5 shrink-0" aria-hidden /><span className="text-sm"><span className="block font-semibold">{name}</span><span className="text-xs text-muted">{text}</span></span></label>; })}</div></fieldset>}
        <Field label="Name" error={wrong.name}>{(props) => <input {...props} name="name" required maxLength={80} defaultValue={monitor?.name} placeholder={{ Http: "Checkout API", Heartbeat: "Backup at night", Certificate: "Certificate of the shop", Dns: "Address of the shop", Tests: "Orders work" }[kind]} />}</Field>
        {kind === "Http" && <Field key="http" label="Address" hint="The page or the health check that should answer." error={wrong.url}>{(props) => <input {...props} name="url" type="url" required maxLength={2000} defaultValue={monitor?.url} placeholder="https://api.example.com/health" />}</Field>}
        {(kind === "Dns" || kind === "Certificate") && <Field key="name" label="Domain" hint={kind === "Dns" ? "Only the name, without https://" : "Only the name. Add a port if it is not 443."} error={wrong.url}>{(props) => <input {...props} name="url" required maxLength={260} defaultValue={monitor?.url} placeholder="example.com" />}</Field>}
        {kind === "Dns" && <div className="grid grid-cols-1 gap-5 sm:grid-cols-[8rem_1fr]"><Field label="Type" error={wrong.recordType}>{(props) => <select {...props} name="record" defaultValue={monitor?.recordType ?? "A"}>{["A", "AAAA", "CNAME", "MX", "NS", "TXT"].map((type) => <option key={type}>{type}</option>)}</select>}</Field><Field label="Has to contain (optional)" hint="Without it, any answer is fine." error={wrong.keyword}>{(props) => <input {...props} name="keyword" maxLength={200} defaultValue={monitor?.keyword ?? ""} placeholder="203.0.113.10" />}</Field></div>}
        {kind === "Certificate" && <Field label="Warn this many days before" error={wrong.warnDays}>{(props) => <input {...props} name="warn" type="number" min={1} max={90} required defaultValue={monitor?.warnDays ?? 14} />}</Field>}
        {kind === "Tests" && <Field label="API tests" hint={tests.length ? "They run in their first environment." : "You have none yet. Create them on the page API tests."} error={wrong.collectionId}>{(props) => <select {...props} key={tests.length} name="tests" required defaultValue={monitor?.collectionId ?? tests[0]?.id}>{tests.map((item) => <option key={item.id} value={item.id}>{item.name}</option>)}</select>}</Field>}
        <div className="grid grid-cols-1 gap-5 sm:grid-cols-2">
          <Field label={kind === "Heartbeat" ? "It runs" : "How often"} error={wrong.intervalSeconds}>{(props) => <select {...props} key={kind} name="interval" defaultValue={monitor?.intervalSeconds ?? usual}>{often.map(([value, label]) => <option key={value} value={value}>{label}</option>)}</select>}</Field>
          {kind === "Heartbeat" && <Field label="It may be late by" error={wrong.graceSeconds}>{(props) => <select {...props} name="grace" defaultValue={monitor?.graceSeconds ?? 300}>{[[60, "1 minute"], [300, "5 minutes"], [900, "15 minutes"], [3600, "1 hour"], [21600, "6 hours"]].map(([value, label]) => <option key={value} value={value}>{label}</option>)}</select>}</Field>}
          {services.length > 0 && <Field label="Service behind it (optional)" hint="Its traces then explain an incident.">{(props) => <select {...props} name="service" defaultValue={monitor?.service ?? ""}><option value="">None</option>{services.map((item) => <option key={item.name}>{item.name}</option>)}</select>}</Field>}
        </div>
        {kind === "Http" && <details open={!!monitor && (monitor.expectedStatus !== null || !!monitor.keyword || monitor.method !== "GET" || monitor.timeoutSeconds !== 10) || Object.keys(wrong).some((name) => ["keyword", "expectedStatus", "timeoutSeconds"].includes(name))} className="rounded-lg border border-line px-4 py-3">
          <summary className="text-sm font-semibold">What counts as working</summary>
          <div className="space-y-5 pt-4">
            <div className="grid grid-cols-1 gap-5 sm:grid-cols-2">
              <Field label="Method" hint="HEAD brings no text.">{(props) => <select {...props} value={method} onChange={(event) => setMethod(event.target.value as "GET" | "HEAD")}><option>GET</option><option>HEAD</option></select>}</Field>
              <Field label="Longest wait in seconds" error={wrong.timeoutSeconds}>{(props) => <input {...props} name="timeout" type="number" min={1} max={30} required defaultValue={monitor?.timeoutSeconds ?? 10} />}</Field>
            </div>
            <Field label="Expected status (optional)" hint="Without it, everything from 200 to 399 is fine." error={wrong.expectedStatus}>{(props) => <input {...props} name="status" type="number" min={100} max={599} defaultValue={monitor?.expectedStatus ?? ""} placeholder="200" />}</Field>
            {method === "GET" && <Field label="Text in the answer (optional)" hint="The check fails when it is missing." error={wrong.keyword}>{(props) => <input {...props} name="keyword" maxLength={200} defaultValue={monitor?.keyword ?? ""} placeholder="ok" />}</Field>}
          </div>
        </details>}
        <Problem error={save.error} />
        <div className="flex justify-end gap-2"><Button look="plain" onClick={onClose}>Cancel</Button><Button type="submit" busy={save.isPending}>{monitor ? "Save" : "Start checking"}</Button></div>
      </form>
    </Dialog>
  );
}
