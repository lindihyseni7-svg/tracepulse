import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { useNavigate } from "react-router";
import { Button, Dialog, Field, Problem } from "../components/ui";
import { api, fieldsOf } from "../lib/api";
import { intervals } from "../lib/format";
import type { Monitor, MonitorSettings } from "../lib/types";

export function MonitorForm({ monitor, onClose }: { monitor?: Monitor; onClose: () => void }) {
  const client = useQueryClient();
  const navigate = useNavigate();
  const [method, setMethod] = useState(monitor?.method ?? "GET");
  const save = useMutation({
    mutationFn: (values: MonitorSettings) => (monitor ? api<null>(`/monitors/${monitor.id}`, "PUT", values) : api<{ id: string }>("/monitors", "POST", values)),
    onSuccess: async (made) => { await client.invalidateQueries(); onClose(); if (made) void navigate(`/monitors/${made.id}`); },
  });
  const wrong = fieldsOf(save.error);
  return (
    <Dialog title={monitor ? "Change the monitor" : "New monitor"} onClose={onClose}>
      <form className="space-y-5" onSubmit={(event) => {
        event.preventDefault();
        const form = new FormData(event.currentTarget);
        const text = (name: string) => String(form.get(name) ?? "").trim();
        save.mutate({ name: text("name"), url: text("url"), method, intervalSeconds: Number(text("interval")), timeoutSeconds: Number(text("timeout")), expectedStatus: text("status") ? Number(text("status")) : null, keyword: text("keyword") || null });
      }}>
        <Field label="Name" error={wrong.name}>{(props) => <input {...props} name="name" required maxLength={80} defaultValue={monitor?.name} placeholder="Checkout API" />}</Field>
        <Field label="Address" hint="The page or the health check that should answer." error={wrong.url}>{(props) => <input {...props} name="url" type="url" required maxLength={2000} defaultValue={monitor?.url} placeholder="https://api.example.com/health" />}</Field>
        <Field label="How often" error={wrong.intervalSeconds}>{(props) => <select {...props} name="interval" defaultValue={monitor?.intervalSeconds ?? 300}>{intervals.map(([value, label]) => <option key={value} value={value}>{label}</option>)}</select>}</Field>
        <details open={!!monitor && (monitor.expectedStatus !== null || !!monitor.keyword || monitor.method !== "GET" || monitor.timeoutSeconds !== 10) || Object.keys(wrong).some((name) => ["keyword", "expectedStatus", "timeoutSeconds"].includes(name))} className="rounded-lg border border-line px-4 py-3">
          <summary className="text-sm font-semibold">What counts as working</summary>
          <div className="space-y-5 pt-4">
            <div className="grid gap-5 sm:grid-cols-2">
              <Field label="Method" hint="HEAD brings no text.">{(props) => <select {...props} value={method} onChange={(event) => setMethod(event.target.value as "GET" | "HEAD")}><option>GET</option><option>HEAD</option></select>}</Field>
              <Field label="Longest wait in seconds" error={wrong.timeoutSeconds}>{(props) => <input {...props} name="timeout" type="number" min={1} max={30} required defaultValue={monitor?.timeoutSeconds ?? 10} />}</Field>
            </div>
            <Field label="Expected status (optional)" hint="Without it, everything from 200 to 399 is fine." error={wrong.expectedStatus}>{(props) => <input {...props} name="status" type="number" min={100} max={599} defaultValue={monitor?.expectedStatus ?? ""} placeholder="200" />}</Field>
            {method === "GET" && <Field label="Text in the answer (optional)" hint="The check fails when it is missing." error={wrong.keyword}>{(props) => <input {...props} name="keyword" maxLength={200} defaultValue={monitor?.keyword ?? ""} placeholder="ok" />}</Field>}
          </div>
        </details>
        <Problem error={save.error} />
        <div className="flex justify-end gap-2"><Button look="plain" onClick={onClose}>Cancel</Button><Button type="submit" busy={save.isPending}>{monitor ? "Save" : "Start checking"}</Button></div>
      </form>
    </Dialog>
  );
}
