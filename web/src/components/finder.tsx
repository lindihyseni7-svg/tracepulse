import { useQuery } from "@tanstack/react-query";
import { CornerDownLeft } from "lucide-react";
import { useState } from "react";
import { useNavigate } from "react-router";
import { api } from "../lib/api";
import type { CollectionRow, Monitor, ServiceMap } from "../lib/types";
import { Dialog, inputClass } from "./ui";

/** One field for every page, service and monitor. The number of a trace opens the trace. */
export function Finder({ pages, onClose }: { pages: { to: string; label: string }[]; onClose: () => void }) {
  const navigate = useNavigate();
  const [text, setText] = useState("");
  const [place, setPlace] = useState(0);
  const items = useQuery({
    queryKey: ["finder"], staleTime: 30_000,
    queryFn: async () => {
      const [services, monitors, tests] = await Promise.all([api<ServiceMap>("/services"), api<Monitor[]>("/monitors"), api<CollectionRow[]>("/collections")]);
      return [...services.services.map((item) => ({ to: `/services/${encodeURIComponent(item.name)}`, label: item.name, sort: "Service" })), ...monitors.map((item) => ({ to: `/monitors/${item.id}`, label: item.name, sort: "Monitor" })), ...tests.map((item) => ({ to: `/tests/${item.id}`, label: item.name, sort: "API tests" }))];
    },
  }).data ?? [];
  const wanted = text.trim().toLowerCase();
  const isTrace = /^[0-9a-f]{32}$/.test(wanted);
  const found = [...(isTrace ? [{ to: `/traces/${wanted}`, label: wanted, sort: "Trace" }] : []), ...[...pages.map((page) => ({ ...page, sort: "Page" })), ...items].filter((item) => item.label.toLowerCase().includes(wanted))].slice(0, 9);
  const go = (to: string) => { onClose(); void navigate(to); };
  return (
    <Dialog title="Find anything" onClose={onClose}>
      <input role="combobox" aria-expanded="true" aria-controls="found" aria-activedescendant={found[place] ? `found-${place}` : undefined} aria-label="Name of a page, service or monitor, or the number of a trace" placeholder="payments, or the number of a trace" value={text} className={inputClass}
        onChange={(event) => { setText(event.target.value); setPlace(0); }}
        onKeyDown={(event) => {
          if (event.key === "ArrowDown" || event.key === "ArrowUp") { event.preventDefault(); setPlace((now) => Math.max(0, Math.min(found.length - 1, now + (event.key === "ArrowDown" ? 1 : -1)))); }
          if (event.key === "Enter" && found[place]) { event.preventDefault(); go(found[place].to); }
        }} />
      <ul id="found" role="listbox" aria-label="Found" className="mt-3 min-h-72">{found.map((item, index) => <li key={item.to} id={`found-${index}`} role="option" aria-selected={index === place} onPointerEnter={() => setPlace(index)} onClick={() => go(item.to)} className={`flex cursor-pointer items-center gap-3 rounded-lg px-3 py-2.5 text-sm ${index === place ? "bg-sunk" : ""}`}><span className="truncate font-semibold">{item.label}</span><span className="ml-auto text-xs text-muted">{item.sort}</span>{index === place && <CornerDownLeft size={14} className="text-muted" aria-hidden />}</li>)}
        {found.length === 0 && <li role="option" aria-selected="false" aria-disabled="true" className="px-3 py-6 text-sm text-muted">Nothing has this name.</li>}</ul>
    </Dialog>
  );
}
