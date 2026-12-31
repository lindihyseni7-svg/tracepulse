import { useQuery } from "@tanstack/react-query";
import { ArrowLeft, ChevronRight, CircleAlert, Search, Timer } from "lucide-react";
import { useMemo, useState } from "react";
import { Link, useNavigate, useParams, useSearchParams } from "react-router";
import { useWidth } from "../components/time-chart";
import { Button, buttonClass, Choice, Copy, Empty, inputClass, Loading, Numbers, PageHead, Panel, Problem, ranges } from "../components/ui";
import { api, useLive } from "../lib/api";
import { ms, plainTarget, plural, share, showHour, showSecond, showTime } from "../lib/format";
import { useServiceColors } from "../lib/services";
import { criticalSteps, findings, placeSteps, type Placed } from "../lib/trace";
import type { ServiceMap, Trace, TraceRow } from "../lib/types";
import { LogLines } from "./logs";
import { useRange } from "./services";

/** One dot for each trace. High dots were slow, and red triangles had an error. */
function Dots({ rows }: { rows: TraceRow[] }) {
  const navigate = useNavigate();
  const [box, width] = useWidth();
  const [chosen, setChosen] = useState<TraceRow | null>(null);
  const height = 190, left = 56, right = 14, top = 12, bottom = 26;
  const times = rows.map((row) => Date.parse(row.startedAt)), first = Math.min(...times), last = Math.max(...times, first + 1);
  const low = Math.floor(Math.log10(Math.max(0.1, Math.min(...rows.map((row) => row.durationMs))))), high = Math.max(low + 1, Math.ceil(Math.log10(Math.max(1, ...rows.map((row) => row.durationMs)))));
  const x = (row: TraceRow) => left + ((Date.parse(row.startedAt) - first) / (last - first)) * (width - left - right);
  const y = (value: number) => height - bottom - ((Math.log10(Math.max(0.1, value)) - low) / (high - low)) * (height - top - bottom);
  return (
    <div ref={box} className="relative">
      {/* The list below has the same traces for the keyboard. */}
      <svg aria-hidden width={width} height={height} onPointerLeave={() => setChosen(null)} className={chosen ? "cursor-pointer" : ""} onClick={() => chosen && void navigate(`/traces/${chosen.traceId}`)}
        onPointerMove={(event) => { const area = event.currentTarget.getBoundingClientRect(), px = event.clientX - area.left, py = event.clientY - area.top; const near = rows.reduce((best, row) => (Math.hypot(x(row) - px, y(row.durationMs) - py) < Math.hypot(x(best) - px, y(best.durationMs) - py) ? row : best)); setChosen(Math.hypot(x(near) - px, y(near.durationMs) - py) < 30 ? near : null); }}>
        {Array.from({ length: high - low + 1 }, (_, index) => 10 ** (low + index)).map((value) => <g key={value}><line x1={left} x2={width - right} y1={y(value)} y2={y(value)} className="stroke-line" /><text x={left - 8} y={y(value) + 4} textAnchor="end" className="fill-muted text-[11px]">{ms(value)}</text></g>)}
        {[0, 0.5, 1].map((part) => <text key={part} x={left + part * (width - left - right)} y={height - 7} textAnchor={part === 0 ? "start" : part === 1 ? "end" : "middle"} className="fill-muted text-[11px]">{showHour(new Date(first + part * (last - first)).toISOString())}</text>)}
        {rows.map((row) => { const px = x(row), py = y(row.durationMs); return row.errors ? <path key={row.traceId} d={`M${px} ${py - 6}l5.5 10h-11z`} className="fill-down stroke-panel" strokeWidth={1.5} /> : <circle key={row.traceId} cx={px} cy={py} r={4.2} className="fill-p95 stroke-panel" strokeWidth={1.5} />; })}
        {chosen && <circle cx={x(chosen)} cy={y(chosen.durationMs)} r={9} fill="none" className="stroke-ink" strokeWidth={2} />}
      </svg>
      {chosen && <div aria-hidden className="pointer-events-none absolute z-10 w-max max-w-64 -translate-x-1/2 rounded-lg border border-line bg-panel px-3 py-2 text-sm shadow-lg" style={{ left: Math.min(width - 100, Math.max(100, x(chosen))), top: Math.min(120, y(chosen.durationMs) + 14) }}><p className="font-semibold">{chosen.name}</p><p className="text-muted">{showSecond(chosen.startedAt)}, {ms(chosen.durationMs)}{chosen.errors > 0 && ", failed"}</p></div>}
      <p className="flex flex-wrap gap-x-5 gap-y-1 text-xs text-muted"><span className="flex items-center gap-1.5"><span className="size-2.5 rounded-full bg-p95" />Worked</span><span className="flex items-center gap-1.5"><svg width="11" height="10" aria-hidden><path d="M5.5 0l5.5 10H0z" className="fill-down" /></svg>With an error</span><span>Each line up is ten times slower</span></p>
    </div>
  );
}

const speeds = [["0", "Any time"], ["100", "Over 100 ms"], ["500", "Over 500 ms"], ["1000", "Over 1 s"], ["3000", "Over 3 s"]];

export function Traces() {
  const [range, setRange] = useRange();
  const [search, setSearch] = useSearchParams();
  const service = search.get("service") ?? "", text = search.get("text") ?? "", minMs = search.get("minMs") ?? "0", failed = search.get("failed") === "true", sort = search.get("sort") === "slowest" ? "slowest" : "newest";
  const set = (name: string, value: string) => setSearch((now) => { if (value && value !== "0" && value !== "false" && value !== "newest") now.set(name, value); else now.delete(name); return now; }, { replace: true });
  const services = useLive<ServiceMap>("/services?range=3d").data?.services ?? [];
  const list = useLive<TraceRow[]>(`/traces?${new URLSearchParams({ range, service, text, minMs, failed: String(failed), sort })}`);
  const [most, setMost] = useState(25);
  const color = useServiceColors();
  const rows = list.data ?? [];
  return (
    <>
      <PageHead title="Traces" action={<Choice label="Time" value={range} options={ranges} onChange={setRange} />}>One trace is the way of one request through all services.</PageHead>
      <form role="search" className="mb-5 grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-[minmax(0,1fr)_11rem_9rem_9rem_auto]" onSubmit={(event) => { event.preventDefault(); set("text", String(new FormData(event.currentTarget).get("text")).trim()); }}>
        <div className="relative"><Search size={16} className="absolute top-3 left-3 text-muted" aria-hidden /><input key={text} name="text" aria-label="Name, error or number of a trace" defaultValue={text} onBlur={(event) => { if (event.target.value.trim() !== text) set("text", event.target.value.trim()); }} placeholder="Name, error or number of a trace" className={`${inputClass} pl-9`} /></div>
        <select aria-label="Service" value={service} onChange={(event) => set("service", event.target.value)} className={inputClass}><option value="">All services</option>{services.map((item) => <option key={item.name}>{item.name}</option>)}</select>
        <select aria-label="How slow" value={minMs} onChange={(event) => set("minMs", event.target.value)} className={inputClass}>{speeds.map(([value, label]) => <option key={value} value={value}>{label}</option>)}</select>
        <select aria-label="Order" value={sort} onChange={(event) => set("sort", event.target.value)} className={inputClass}><option value="newest">Newest first</option><option value="slowest">Slowest first</option></select>
        <label className="flex min-h-10 items-center gap-2 text-sm font-semibold"><input type="checkbox" checked={failed} onChange={(event) => set("failed", String(event.target.checked))} className="size-4 accent-accent" />Only errors</label>
      </form>
      {list.isPending ? <Loading /> : !list.data ? <Problem error={list.error} /> : rows.length === 0 ? <Empty title="No trace fits" action={services.length === 0 ? <Link to="/connect" className={buttonClass()}>Connect a service</Link> : undefined}>{services.length === 0 ? "No service has sent anything yet." : "Choose a longer time or fewer conditions."}</Empty> : (
        <Panel>
          <div className="border-b border-line p-5"><Dots rows={rows} /></div>
          <p className="px-5 pt-4 text-sm text-muted">{rows.length === 200 ? "The first 200 traces" : plural(rows.length, "trace")}</p>
          <ul className="divide-y divide-line pt-2">{rows.slice(0, most).map((row) => (
            <li key={row.traceId} className="relative grid grid-cols-[minmax(0,1fr)_auto] items-center gap-x-4 gap-y-1 px-5 py-3 text-sm hover:bg-sunk/50 md:grid-cols-[minmax(0,1.4fr)_minmax(0,1fr)_7rem_5rem]">
              <p className="flex min-w-0 items-center gap-2">{row.errors > 0 ? <CircleAlert size={16} className="shrink-0 text-down" aria-label="Failed" /> : <span className={`mx-1 size-2 shrink-0 rounded-full ${color(row.service).bg}`} aria-hidden />}<Link to={`/traces/${row.traceId}`} className="truncate font-bold after:absolute after:inset-0">{row.name}</Link></p>
              <p className="order-last col-span-2 flex min-w-0 flex-wrap gap-x-3 text-xs text-muted md:order-none md:col-span-1">{row.services.map((name) => <span key={name} className="flex items-center gap-1.5"><span className={`size-2 rounded-[2px] ${color(name).bg}`} aria-hidden />{name}</span>)}</p>
              <p className="hidden text-muted tabular-nums md:block">{showSecond(row.startedAt)}</p><p className="text-right font-bold tabular-nums">{ms(row.durationMs)}</p>
            </li>
          ))}</ul>
          {rows.length > most && <div className="border-t border-line p-4 text-center"><Button look="plain" onClick={() => setMost((now) => now + 50)}>Show more</Button></div>}
        </Panel>
      )}
    </>
  );
}

function StepDetail({ step }: { step: Placed }) {
  const values = Object.entries(step.attributes?.values ?? {});
  return (
    <div className="space-y-5 p-5 text-sm">
      <div><p className="text-muted">{step.service}</p><h2 className="mt-0.5 text-lg font-bold break-words">{step.name}</h2></div>
      {step.error && <p className="rounded-lg bg-down-soft px-3 py-2.5 font-semibold break-words text-down">{step.error}</p>}
      <dl className="grid grid-cols-2 gap-4"><div><dt className="text-muted">Took</dt><dd className="text-lg font-bold">{ms(step.durationMs)}</dd></div><div><dt className="text-muted">Usually</dt><dd className="text-lg font-bold">{step.usualMs === null ? "–" : ms(step.usualMs)}</dd></div><div><dt className="text-muted">By itself</dt><dd className="font-semibold">{ms(step.ownMs)}</dd></div><div><dt className="text-muted">Began after</dt><dd className="font-semibold">{ms(step.startMs)}</dd></div></dl>
      {step.attributes?.events?.map((event, index) => <details key={index} open={event.name === "exception"} className="rounded-lg border border-line px-3 py-2"><summary className="font-semibold">{event.name} after {ms(event.afterMs)}</summary><dl className="mt-2 space-y-2">{Object.entries(event.values).map(([name, value]) => <div key={name}><dt className="text-xs text-muted">{name}</dt><dd className="max-h-52 overflow-auto font-mono text-xs break-words whitespace-pre-wrap">{String(value)}</dd></div>)}</dl></details>)}
      {values.length > 0 && <dl className="divide-y divide-line border-t border-line">{values.map(([name, value]) => <div key={name} className="py-2"><dt className="text-xs text-muted">{name}</dt><dd className="font-mono text-xs break-words">{typeof value === "object" ? JSON.stringify(value) : String(value)}</dd></div>)}</dl>}
    </div>
  );
}

export function TracePage() {
  const { id = "" } = useParams();
  const [search, setSearch] = useSearchParams();
  const data = useQuery({ queryKey: ["trace", id], queryFn: () => api<Trace>(`/traces/${encodeURIComponent(id)}`) });
  const color = useServiceColors();
  const [closed, setClosed] = useState<Set<string>>(new Set());
  const steps = data.data?.steps;
  const view = useMemo(() => { if (!steps) return null; const { rows, totalMs } = placeSteps(steps); return { rows, totalMs, critical: criticalSteps(rows), found: findings(rows, totalMs) }; }, [steps]);
  const back = <Link to="/traces" className="mb-3 inline-flex items-center gap-1.5 text-sm font-semibold text-muted hover:text-ink"><ArrowLeft size={16} aria-hidden />All traces</Link>;
  if (data.isPending) return <Loading />;
  if (!data.data || !view) return <><PageHead title="Trace" above={back} /><Problem error={data.error} /><p className="mt-4 text-muted">Single traces are kept for 3 days.</p></>;
  const { rows, totalMs, critical, found } = view;
  const root = rows[0]!;
  const picked = rows.find((row) => row.spanId === search.get("step")) ?? rows.find((row) => row.spanId === found[0]?.spanId) ?? root;
  const pick = (spanId: string) => setSearch({ step: spanId }, { replace: true });
  const hidden = new Set<string>();
  for (const row of rows) if (row.parentId && (hidden.has(row.parentId) || closed.has(row.parentId))) hidden.add(row.spanId);
  const own = [...Map.groupBy(rows, (row) => row.service)].map(([service, items]) => ({ service, time: items.reduce((sum, item) => sum + item.ownMs, 0) })).sort((a, b) => b.time - a.time);
  const allOwn = own.reduce((sum, item) => sum + item.time, 0) || 1;
  const shown = rows.filter((row) => !hidden.has(row.spanId));
  return (
    <>
      <PageHead title={root.name} above={back} action={<Copy text={data.data.traceId} label="Copy the number" />}><span className="break-all">{root.service}, {showTime(root.startedAt)}. <span className="font-mono text-sm">{data.data.traceId}</span></span></PageHead>
      <div className="space-y-6">
        <Numbers items={[{ label: "Took", value: ms(totalMs), note: root.usualMs !== null ? `usually ${ms(root.usualMs)}` : undefined }, { label: "Steps", value: rows.length, note: data.data.isCut ? "only the first 1000" : undefined }, { label: "Services", value: own.length }, { label: "Errors", value: rows.filter((row) => row.isError).length, tone: rows.some((row) => row.isError) ? "bad" : undefined }]} />
        {found.length > 0 && <ul className="space-y-2">{found.map((item) => <li key={item.title} className="rise"><button type="button" onClick={() => pick(item.spanId)} className={`flex w-full items-start gap-3 rounded-xl px-5 py-4 text-left ${item.tone === "bad" ? "bg-down-soft text-down" : "bg-late-soft text-late"}`}>{item.tone === "bad" ? <CircleAlert size={20} className="mt-0.5 shrink-0" aria-hidden /> : <Timer size={20} className="mt-0.5 shrink-0" aria-hidden />}<span><span className="block font-bold">{item.title}</span><span className="text-sm">{item.text}</span></span></button></li>)}</ul>}
        <div className="grid grid-cols-1 items-start gap-6 xl:grid-cols-[minmax(0,1fr)_21rem]">
          <Panel title="Timeline" note="The thin line marks the steps that decided how long it took">
            <div className="px-5 pt-3" aria-label="Where the time was spent" role="img"><span className="flex h-3 gap-[2px] overflow-hidden rounded">{own.map((item) => <span key={item.service} className={`grow min-w-[2px] ${color(item.service).bg}`} style={{ flexBasis: `${(item.time / allOwn) * 100}%`, flexGrow: 0 }} />)}</span></div>
            <p className="flex flex-wrap gap-x-4 gap-y-1 px-5 pt-2 text-xs text-muted">{own.map((item) => <span key={item.service} className="flex items-center gap-1.5"><span className={`size-2.5 rounded-sm ${color(item.service).bg}`} aria-hidden />{item.service} {share(item.time, allOwn)}</span>)}</p>
            <div className="overflow-x-auto pt-4 pb-3" tabIndex={0} role="region" aria-label="Steps of the trace"><ul className="min-w-[38rem]">
              {shown.map((row) => (
                <li key={row.spanId} className={`relative grid grid-cols-[minmax(0,19rem)_minmax(0,1fr)] items-center gap-3 px-3 text-sm ${picked.spanId === row.spanId ? "bg-sunk" : "hover:bg-sunk/50"}`}>
                  <span className="flex min-w-0 items-center gap-1 py-1" style={{ paddingLeft: Math.min(row.depth, 10) * 14 }}>
                    {row.children.length > 0 ? <button type="button" aria-expanded={!closed.has(row.spanId)} aria-label={`Steps below ${row.name}`} onClick={() => setClosed((now) => { const next = new Set(now); if (!next.delete(row.spanId)) next.add(row.spanId); return next; })} className="relative z-10 grid size-6 shrink-0 place-items-center rounded text-muted hover:bg-line"><ChevronRight size={14} aria-hidden className={closed.has(row.spanId) ? "" : "rotate-90"} /></button> : <span className="w-6 shrink-0" />}
                    <button type="button" aria-pressed={picked.spanId === row.spanId} onClick={() => pick(row.spanId)} className="flex min-h-8 min-w-0 items-center gap-2 text-left after:absolute after:inset-0"><span className={`size-2.5 shrink-0 rounded-sm ${color(row.service).bg}`} aria-hidden /><span className={`truncate ${row.isError ? "font-semibold text-down" : "font-semibold"}`}>{row.name}</span><span className="shrink-0 text-xs text-muted">{row.target && row.children.length === 0 ? plainTarget(row.target) : row.service}</span></button>
                  </span>
                  <span className="relative block h-6" aria-hidden>
                    <span className={`grow absolute top-1.5 h-3 min-w-[3px] rounded-[3px] ${color(row.service).bg} ${row.kind === "Client" && row.children.length > 0 ? "opacity-45" : ""} ${row.isError ? "outline-2 outline-down" : ""}`} style={{ left: `${(row.startMs / totalMs) * 100}%`, width: `${(row.durationMs / totalMs) * 100}%` }} />
                    {critical.has(row.spanId) && <span className="absolute bottom-0 h-[2px] bg-ink" style={{ left: `${(row.startMs / totalMs) * 100}%`, width: `max(3px, ${(row.durationMs / totalMs) * 100}%)` }} />}
                    <span className={`absolute top-0.5 text-xs text-muted tabular-nums ${(row.startMs + row.durationMs) / totalMs > 0.82 ? "-translate-x-full pr-1.5" : "pl-1.5"}`} style={{ left: `${((row.startMs + row.durationMs) / totalMs > 0.82 ? row.startMs : row.startMs + row.durationMs) / totalMs * 100}%` }}>{(row.startMs / totalMs) < 0.1 && (row.startMs + row.durationMs) / totalMs > 0.82 ? "" : ms(row.durationMs)}</span>
                  </span>
                </li>
              ))}
            </ul></div>
          </Panel>
          <Panel className="xl:sticky xl:top-6 xl:max-h-[calc(100vh-3rem)] xl:overflow-y-auto"><StepDetail step={picked} /></Panel>
        </div>
        <Panel title="Logs of this request"><LogLines lines={data.data.logs} empty="The services wrote no logs for it." /></Panel>
      </div>
    </>
  );
}
