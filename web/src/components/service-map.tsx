import { Database, Globe, Inbox, Minus, Plus, Server } from "lucide-react";
import { useMemo, useState } from "react";
import { useNavigate } from "react-router";
import { count, ms, plainTarget, share } from "../lib/format";
import { layoutMap } from "../lib/map";
import { healthOf } from "../lib/services";
import type { ServiceMap as Data } from "../lib/types";

const boxWidth = 164, boxHeight = 58;
const sorts = { db: { icon: Database, text: "Database" }, queue: { icon: Inbox, text: "Queue" }, web: { icon: Globe, text: "Outside" } } as const;

/** Every service with its callers on the left. The dots on a line move in the direction of the calls. */
export function ServiceMap({ data, focus }: { data: Data; focus?: string }) {
  const navigate = useNavigate();
  const [chosen, setChosen] = useState<string | null>(null);
  const [zoom, setZoom] = useState(() => (window.innerWidth < 640 ? 0.6 : 1));
  const layout = useMemo(() => layoutMap(data.services.map((service) => service.name), data.edges, 236, 88), [data]);
  const services = new Map(data.services.map((service) => [service.name, service]));
  const at = new Map(layout.nodes.map((node) => [node.id, node]));
  const picked = chosen ?? focus ?? null;
  const near = new Set(picked ? data.edges.filter((edge) => edge.from === picked || edge.to === picked).flatMap((edge) => [edge.from, edge.to]).concat(picked) : []);
  const edge = data.edges.find((item) => `${item.from}>${item.to}` === chosen);
  const maxCalls = Math.max(1, ...data.edges.map((item) => item.calls));
  return (
    <div className="relative">
      <div className="overflow-x-auto" tabIndex={0} role="region" aria-label="Map of the services">
        <div className="relative mx-auto" style={{ width: layout.width * zoom, height: (layout.height + 24) * zoom }}>
          <div className="absolute top-0 left-0 origin-top-left" style={{ width: layout.width, height: layout.height + 24, transform: `scale(${zoom})` }}>
            <svg width={layout.width} height={layout.height + 24} className="absolute inset-0">
              {data.edges.map((item) => {
                const from = at.get(item.from)!, to = at.get(item.to)!, key = `${item.from}>${item.to}`;
                const back = to.x <= from.x, x1 = from.x + (back ? 0 : boxWidth / 2), x2 = to.x - (back ? 0 : boxWidth / 2), y1 = from.y + 12, y2 = to.y + 12;
                const path = back ? `M${x1} ${y1 + 30}C${x1} ${y1 + 90},${x2} ${y2 + 90},${x2} ${y2 + 30}` : `M${x1} ${y1}C${(x1 + x2) / 2} ${y1},${(x1 + x2) / 2} ${y2},${x2} ${y2}`;
                const bad = item.errors > 0 && item.errors / item.calls > 0.05, dim = picked !== null && !(chosen === key || item.from === picked || item.to === picked);
                return (
                  <g key={key} opacity={dim ? 0.18 : 1} className="transition-opacity" onPointerEnter={() => setChosen(key)} onPointerLeave={() => setChosen(null)}>
                    <path d={path} fill="none" stroke="transparent" strokeWidth={18} />
                    <path d={path} fill="none" className={bad ? "stroke-down/45" : "stroke-line"} strokeWidth={1.5 + (item.calls / maxCalls) * 3} />
                    <path d={path} fill="none" className={`flow ${bad ? "stroke-down" : "stroke-p95"}`} strokeWidth={2.5} />
                  </g>
                );
              })}
            </svg>
            {layout.nodes.map((node) => {
              const service = services.get(node.id), sort = sorts[node.id.split(":")[0] as keyof typeof sorts];
              const health = service ? healthOf(service) : "quiet", Icon = service ? Server : (sort?.icon ?? Globe), dim = picked !== null && !near.has(node.id) && !(edge && (edge.from === node.id || edge.to === node.id));
              const style = { left: node.x - boxWidth / 2, top: node.y + 12 - boxHeight / 2, width: boxWidth, height: boxHeight };
              const inner = <><span className={`grid size-8 shrink-0 place-items-center rounded-lg ${health === "bad" ? "bg-down text-panel" : "bg-sunk text-muted"}`}><Icon size={17} aria-hidden /></span><span className="min-w-0 text-left"><span className="block truncate text-sm font-bold">{plainTarget(node.id)}</span><span className={`block truncate text-xs ${health === "bad" ? "font-semibold text-down" : "text-muted"}`}>{service ? health === "bad" ? `${share(service.errors, service.requests)} errors` : service.requests ? `${count(service.requests)} requests` : "No requests" : sort?.text}</span></span></>;
              const look = `absolute flex items-center gap-2.5 rounded-xl border bg-panel px-2.5 transition-opacity ${dim ? "opacity-30" : ""} ${health === "bad" ? "border-down" : service ? "border-line" : "border-dashed border-line"} ${focus === node.id ? "ring-2 ring-accent" : ""}`;
              return service
                ? <button key={node.id} type="button" className={`${look} hover:border-muted`} style={style} onClick={() => void navigate(`/services/${encodeURIComponent(node.id)}`)} onPointerEnter={() => setChosen(node.id)} onPointerLeave={() => setChosen(null)} onFocus={() => setChosen(node.id)} onBlur={() => setChosen(null)}>{inner}</button>
                : <div key={node.id} className={look} style={style} onPointerEnter={() => setChosen(node.id)} onPointerLeave={() => setChosen(null)}>{inner}</div>;
            })}
          </div>
        </div>
      </div>
      <div className="mt-3 flex min-h-10 flex-wrap items-center justify-between gap-3 text-sm">
        <p className="text-muted" aria-live="polite">{edge ? <><span className="font-semibold text-ink">{plainTarget(edge.from)} calls {plainTarget(edge.to)}</span>: {count(edge.calls)} times, {share(edge.errors, edge.calls)} errors, 95 of 100 within {ms(edge.p95Ms)}</> : "Dots move in the direction of the calls. Point at a line for its numbers, or open a service."}</p>
        <div className="flex gap-1"><button type="button" aria-label="Smaller map" disabled={zoom <= 0.6} onClick={() => setZoom((now) => now - 0.2)} className="grid size-9 place-items-center rounded-lg border border-line hover:border-muted disabled:opacity-40"><Minus size={16} aria-hidden /></button><button type="button" aria-label="Bigger map" disabled={zoom >= 1.4} onClick={() => setZoom((now) => now + 0.2)} className="grid size-9 place-items-center rounded-lg border border-line hover:border-muted disabled:opacity-40"><Plus size={16} aria-hidden /></button></div>
      </div>
      <details className="mt-1 text-sm"><summary className="w-fit text-xs text-muted hover:text-ink">Show the calls as a table</summary>
        <div className="mt-2 max-h-72 overflow-auto" tabIndex={0} role="region" aria-label="Calls between services as a table"><table className="w-full text-left"><thead className="text-muted"><tr><th className="py-1 pr-4 font-medium">From</th><th className="pr-4 font-medium">To</th><th className="pr-4 font-medium">Calls</th><th className="pr-4 font-medium">Errors</th><th className="font-medium">95 of 100 within</th></tr></thead>
          <tbody>{data.edges.map((item) => <tr key={`${item.from}>${item.to}`} className="border-t border-line"><td className="py-1 pr-4">{item.from}</td><td className="pr-4">{plainTarget(item.to)}</td><td className="pr-4 tabular-nums">{item.calls}</td><td className={`pr-4 tabular-nums ${item.errors ? "text-down" : ""}`}>{item.errors}</td><td className="tabular-nums">{ms(item.p95Ms)}</td></tr>)}</tbody></table></div>
      </details>
    </div>
  );
}
