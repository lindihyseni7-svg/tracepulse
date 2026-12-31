import { Search } from "lucide-react";
import { useState } from "react";
import { Link, useSearchParams } from "react-router";
import { TimeChart } from "../components/time-chart";
import { Button, Choice, Empty, inputClass, Loading, PageHead, Panel, Problem, ranges } from "../components/ui";
import { useLive } from "../lib/api";
import { plural, showSecond, showTime } from "../lib/format";
import { useServiceColors } from "../lib/services";
import type { LogLine, LogPage, ServiceMap } from "../lib/types";
import { useRange } from "./services";

const level = (severity: number) => (severity >= 21 ? ["Fatal", "text-down"] : severity >= 17 ? ["Error", "text-down"] : severity >= 13 ? ["Warning", "text-late"] : severity >= 9 ? ["Info", "text-muted"] : severity > 0 ? ["Debug", "text-muted"] : ["Log", "text-muted"]) as [string, string];

export function LogLines({ lines, empty, withTrace = false }: { lines: LogLine[]; empty: string; withTrace?: boolean }) {
  const color = useServiceColors();
  if (lines.length === 0) return <p className="px-5 pt-2 pb-6 text-muted">{empty}</p>;
  return (
    <ul className="divide-y divide-line pt-3 text-sm">{lines.map((line) => { const [word, tone] = level(line.severity); return (
      <li key={line.id} className="grid grid-cols-[auto_minmax(0,1fr)] gap-x-4 gap-y-1 px-5 py-2.5 md:grid-cols-[5rem_4.5rem_8rem_minmax(0,1fr)_auto]">
        <time dateTime={line.at} title={showTime(line.at)} className="font-mono text-xs leading-5 text-muted">{showSecond(line.at)}</time><span className={`text-xs leading-5 font-bold ${tone}`}>{word}</span>
        <span className="flex items-center gap-1.5 self-start truncate text-xs leading-5 text-muted"><span className={`size-2 shrink-0 rounded-[2px] ${color(line.service).bg}`} aria-hidden />{line.service}</span>
        <span className="col-span-2 min-w-0 break-words md:col-span-1">{line.text}{line.attributes?.values && <span className="block font-mono text-xs text-muted">{Object.entries(line.attributes.values).map(([name, value]) => `${name}=${typeof value === "object" ? JSON.stringify(value) : String(value)}`).join("  ")}</span>}</span>
        {withTrace && line.traceId && <Link to={`/traces/${line.traceId}`} className="self-start text-xs leading-5 font-semibold text-accent underline underline-offset-4">Trace</Link>}
      </li>
    ); })}</ul>
  );
}

export function Logs() {
  const [range, setRange] = useRange();
  const [search, setSearch] = useSearchParams();
  const service = search.get("service") ?? "", text = search.get("text") ?? "", severity = search.get("severity") ?? "0";
  const set = (name: string, value: string) => setSearch((now) => { if (value && value !== "0") now.set(name, value); else now.delete(name); return now; }, { replace: true });
  const services = useLive<ServiceMap>("/services?range=3d").data?.services ?? [];
  const [most, setMost] = useState(50);
  const page = useLive<LogPage>(`/logs?${new URLSearchParams({ range, service, text, severity })}`);
  return (
    <>
      <PageHead title="Logs" action={<Choice label="Time" value={range} options={ranges} onChange={setRange} />}>What the services wrote. A line that belongs to a request leads to its trace.</PageHead>
      <form role="search" className="mb-5 grid grid-cols-1 gap-3 sm:grid-cols-[minmax(0,1fr)_11rem_11rem]" onSubmit={(event) => { event.preventDefault(); set("text", String(new FormData(event.currentTarget).get("text")).trim()); }}>
        <div className="relative"><Search size={16} className="absolute top-3 left-3 text-muted" aria-hidden /><input key={text} name="text" aria-label="Text in the log" defaultValue={text} onBlur={(event) => { if (event.target.value.trim() !== text) set("text", event.target.value.trim()); }} placeholder="Text in the log" className={`${inputClass} pl-9`} /></div>
        <select aria-label="Service" value={service} onChange={(event) => set("service", event.target.value)} className={inputClass}><option value="">All services</option>{services.map((item) => <option key={item.name}>{item.name}</option>)}</select>
        <select aria-label="Importance" value={severity} onChange={(event) => set("severity", event.target.value)} className={inputClass}><option value="0">Everything</option><option value="9">Info and above</option><option value="13">Warnings and errors</option><option value="17">Only errors</option></select>
      </form>
      {page.isPending ? <Loading /> : !page.data ? <Problem error={page.error} /> : page.data.lines.length === 0 ? <Empty title="No line fits">{services.length === 0 ? "No service has sent logs yet." : "Choose a longer time or another word."}</Empty> : (
        <Panel>
          <div className="border-b border-line p-5"><TimeChart label="Lines of the log" kind="bars" height={140} {...page.data} points={page.data.counts.map((item) => ({ at: item.at, values: [item.others, item.warnings, item.errors] }))} show={(value) => String(Math.round(value * 10) / 10)} series={[{ name: "Other", fill: "fill-p50", stroke: "stroke-p50", background: "bg-p50" }, { name: "Warnings", fill: "fill-late", stroke: "stroke-late", background: "bg-late" }, { name: "Errors", fill: "fill-down", stroke: "stroke-down", background: "bg-down" }]} /></div>
          <p className="px-5 pt-4 text-sm text-muted">{page.data.lines.length === 200 ? "The newest 200 lines" : plural(page.data.lines.length, "line")}</p>
          <LogLines lines={page.data.lines.slice(0, most)} empty="" withTrace />
          {page.data.lines.length > most && <div className="border-t border-line p-4 text-center"><Button look="plain" onClick={() => setMost((now) => now + 50)}>Show more</Button></div>}
        </Panel>
      )}
    </>
  );
}
