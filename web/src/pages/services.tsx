import { useMutation, useQueryClient } from "@tanstack/react-query";
import { ArrowLeft, SlidersHorizontal } from "lucide-react";
import { useState } from "react";
import { Link, useParams, useSearchParams } from "react-router";
import { ServiceMap as Map } from "../components/service-map";
import { Spark, TimeChart } from "../components/time-chart";
import { Button, buttonClass, Choice, Dialog, Empty, Field, Loading, Numbers, PageHead, Panel, Problem, ranges } from "../components/ui";
import { api, fieldsOf, useLive } from "../lib/api";
import { ago, count, ms, plainTarget, share, showTime } from "../lib/format";
import { healthOf } from "../lib/services";
import type { Service, ServiceDetail, ServiceMap, Span } from "../lib/types";

export function useRange(first: Span = "1h") {
  const [search, setSearch] = useSearchParams();
  const range = ranges.find(([key]) => key === search.get("range"))?.[0] ?? first;
  return [range, (next: Span) => setSearch((now) => { now.set("range", next); return now; }, { replace: true })] as const;
}

export function Services() {
  const [range, setRange] = useRange();
  const data = useLive<ServiceMap>(`/services?range=${range}`);
  const services = data.data?.services ?? [];
  return (
    <>
      <PageHead title="Services" action={<><Link to="/connect" className={buttonClass("plain")}>Connect a service</Link><Choice label="Time" value={range} options={ranges} onChange={setRange} /></>}>Who calls whom, how fast, and where it fails.</PageHead>
      {data.isPending ? <Loading /> : !data.data ? <Problem error={data.error} /> : services.length === 0 ? <Empty title="No service has sent anything yet" action={<Link to="/connect" className={buttonClass()}>Connect a service</Link>}>Programs with OpenTelemetry send their traces here. Then this page draws the map by itself.</Empty> : (
        <div className="space-y-6">
          <Panel title="Map"><div className="p-5"><Map data={data.data} /></div></Panel>
          <Panel title="Numbers" note="50, 95 and 99 of 100 requests were at most this slow"><div className="overflow-x-auto pt-3" tabIndex={0} role="region" aria-label="Numbers of the services"><table className="w-full min-w-[46rem] text-left text-sm">
            <thead className="text-muted"><tr className="border-b border-line">{["Service", "Requests", "", "Errors", "50 of 100", "95 of 100", "99 of 100", "Version"].map((name, index) => <th key={index} className={`py-2 pr-4 font-medium ${index === 0 ? "pl-5" : ""}`}>{name || <span className="sr-only">Over time</span>}</th>)}</tr></thead>
            <tbody>{services.map((service) => <tr key={service.name} className="relative border-b border-line last:border-0 hover:bg-sunk/50"><td className="py-3 pr-4 pl-5 font-bold"><Link to={`/services/${encodeURIComponent(service.name)}?range=${range}`} className="after:absolute after:inset-0">{service.name}</Link></td><td className="pr-4 tabular-nums">{count(service.requests)}</td><td className="w-40 pr-6"><Spark values={service.traffic} /></td><td className={`pr-4 tabular-nums ${healthOf(service) === "bad" ? "font-bold text-down" : ""}`}>{share(service.errors, service.requests)}</td><td className="pr-4 tabular-nums">{ms(service.p50Ms)}</td><td className="pr-4 font-semibold tabular-nums">{ms(service.p95Ms)}</td><td className="pr-4 tabular-nums">{ms(service.p99Ms)}</td><td className="pr-5 font-mono text-xs text-muted">{service.version ?? "–"}</td></tr>)}</tbody>
          </table></div></Panel>
        </div>
      )}
    </>
  );
}

function Limits({ service, onClose }: { service: Service; onClose: () => void }) {
  const client = useQueryClient();
  const save = useMutation({ mutationFn: (values: object) => api(`/services/${encodeURIComponent(service.name)}`, "PUT", values), onSuccess: async () => { await client.invalidateQueries(); onClose(); } });
  const wrong = fieldsOf(save.error);
  return (
    <Dialog title={`When ${service.name} counts as broken`} onClose={onClose}>
      <form className="space-y-5" onSubmit={(event) => { event.preventDefault(); const form = new FormData(event.currentTarget); save.mutate({ maxErrorPercent: Number(form.get("errors")), maxP95Ms: form.get("time") ? Number(form.get("time")) : null }); }}>
        <p className="text-sm text-muted">TracePulse looks at the last five minutes, once there are at least 10 requests. The incident opens at the service where the problem begins.</p>
        <Field label="Failed requests in percent" error={wrong.maxErrorPercent}>{(props) => <input {...props} name="errors" type="number" min={0.1} max={100} step={0.1} required defaultValue={service.maxErrorPercent} />}</Field>
        <Field label="Slow answers in milliseconds (optional)" hint="Opens an incident when 95 of 100 requests are not faster than this." error={wrong.maxP95Ms}>{(props) => <input {...props} name="time" type="number" min={10} max={60000} defaultValue={service.maxP95Ms ?? ""} placeholder="800" />}</Field>
        <Problem error={save.error} /><div className="flex justify-end gap-2"><Button look="plain" onClick={onClose}>Cancel</Button><Button type="submit" busy={save.isPending}>Save</Button></div>
      </form>
    </Dialog>
  );
}

const line = { p50: { name: "50 of 100", fill: "fill-p50", stroke: "stroke-p50", background: "bg-p50" }, p95: { name: "95 of 100", fill: "fill-p95", stroke: "stroke-p95", background: "bg-p95" }, p99: { name: "99 of 100", fill: "fill-p99", stroke: "stroke-p99", background: "bg-p99" } };

export function ServicePage() {
  const { name = "" } = useParams();
  const [range, setRange] = useRange();
  const [limits, setLimits] = useState(false);
  const data = useLive<ServiceDetail>(`/services/${encodeURIComponent(name)}?range=${range}`);
  const back = <Link to="/services" className="mb-3 inline-flex items-center gap-1.5 text-sm font-semibold text-muted hover:text-ink"><ArrowLeft size={16} aria-hidden />All services</Link>;
  if (data.isPending) return <Loading />;
  if (!data.data) return <><PageHead title="Service" above={back} /><Problem error={data.error} /></>;
  const { service, points, operations, errors, releases, edges, from, to, bucketSeconds } = data.data;
  const marks = releases.slice(0, -1).map((release) => ({ at: release.firstSeenAt, text: release.version }));
  const time = { from, to, bucketSeconds, marks };
  const slowest = Math.max(1, ...operations.map((item) => item.totalMs));
  return (
    <>
      <PageHead title={service.name} above={back} action={<><Button look="plain" onClick={() => setLimits(true)}><SlidersHorizontal size={16} aria-hidden />Limits</Button><Choice label="Time" value={range} options={ranges} onChange={setRange} /></>}>Last heard from {ago(service.lastSeenAt)}{service.version && `, version ${service.version}`}</PageHead>
      <div className="space-y-6">
        {service.incidentId && <Link to={`/incidents/${service.incidentId}`} className="flex flex-wrap items-center justify-between gap-3 rounded-xl bg-down-soft px-5 py-4 font-semibold text-down hover:underline">This service has an open incident<span className="text-sm">Look at its cause</span></Link>}
        <Numbers items={[{ label: "Requests", value: count(service.requests), note: `${service.perMinute.toFixed(1)} a minute` }, { label: "Errors", value: share(service.errors, service.requests), note: `limit ${service.maxErrorPercent}%`, tone: healthOf(service) === "bad" ? "bad" : undefined }, { label: "95 of 100 within", value: ms(service.p95Ms), note: service.maxP95Ms ? `limit ${ms(service.maxP95Ms)}` : "no limit set" }, { label: "99 of 100 within", value: ms(service.p99Ms) }]} />
        <div className="grid grid-cols-1 gap-6 xl:grid-cols-2">
          <Panel title="Requests"><div className="p-5"><TimeChart {...time} label="Requests" kind="bars" show={(value) => String(Math.round(value * 10) / 10)} points={points.map((point) => ({ at: point.at, values: [point.requests - point.errors, point.errors] }))} series={[{ name: "Worked", fill: "fill-p95", stroke: "stroke-p95", background: "bg-p95" }, { name: "Failed", fill: "fill-down", stroke: "stroke-down", background: "bg-down" }]} /></div></Panel>
          <Panel title="Time of an answer"><div className="p-5"><TimeChart {...time} label="Time of an answer" kind="lines" show={ms} points={points.map((point) => ({ at: point.at, values: [point.p50Ms, point.p95Ms, point.p99Ms] }))} series={[line.p50, line.p95, line.p99]} /></div></Panel>
        </div>
        {edges.length > 0 && <Panel title="Neighbors"><div className="p-5"><Map focus={service.name} data={{ from, to, edges, services: [service] }} /></div></Panel>}
        <div className="grid grid-cols-1 items-start gap-6 xl:grid-cols-[minmax(0,1.5fr)_minmax(0,1fr)]">
          <Panel title="What it does" note="Sorted by the time that was spent on it">
            {operations.length === 0 ? <p className="px-5 py-8 text-muted">Nothing in this time.</p> : <ul className="divide-y divide-line pt-3">{operations.map((item) => (
              <li key={item.name + item.kind} className="relative px-5 py-3 text-sm hover:bg-sunk/50"><div className="flex items-baseline justify-between gap-4"><Link to={`/traces?service=${encodeURIComponent(service.name)}&text=${encodeURIComponent(item.name)}&range=${range}`} className="min-w-0 truncate font-semibold after:absolute after:inset-0">{item.name}</Link><span className="shrink-0 text-muted tabular-nums">{count(item.requests)} times{item.errors > 0 && <span className="text-down">, {share(item.errors, item.requests)} errors</span>}</span></div>
                <div className="mt-2 flex items-center gap-4"><span aria-hidden className="h-1.5 flex-1 rounded-full bg-sunk"><span className={`grow block h-full rounded-full ${item.kind === "Server" || item.kind === "Consumer" ? "bg-p95" : "bg-p50"}`} style={{ width: `${Math.max(1, (item.totalMs / slowest) * 100)}%` }} /></span><span className="w-40 text-right text-xs text-muted tabular-nums">usually {ms(item.p50Ms)}, up to {ms(item.p95Ms)}</span></div></li>
            ))}</ul>}
          </Panel>
          <div className="space-y-6">
            <Panel title="Errors">{errors.length === 0 ? <p className="px-5 pt-1 pb-6 text-muted">No errors in this time.</p> : <ul className="divide-y divide-line pt-3">{errors.map((item) => <li key={item.text + item.name} className="relative px-5 py-3 text-sm hover:bg-sunk/50"><p className="flex justify-between gap-3"><Link to={`/traces/${item.traceId}`} className="min-w-0 font-semibold break-words after:absolute after:inset-0">{item.text}</Link><span className="shrink-0 font-bold text-down tabular-nums">{item.count}</span></p><p className="mt-0.5 text-muted">{item.name}, last {ago(item.lastAt)}</p></li>)}</ul>}</Panel>
            {releases.length > 0 && <Panel title="Versions"><ul className="divide-y divide-line pt-3">{releases.map((release, index) => <li key={release.version} className="flex items-center justify-between gap-3 px-5 py-2.5 text-sm"><span className="font-mono font-semibold">{release.version}</span>{index === 0 && <span className="rounded-full bg-sunk px-2 py-0.5 text-xs font-semibold">newest</span>}<span className="ml-auto text-muted">{index === releases.length - 1 ? "seen since" : "first seen"} {showTime(release.firstSeenAt)}</span></li>)}</ul></Panel>}
            {edges.length > 0 && <p className="px-1 text-sm text-muted">It calls {edges.filter((edge) => edge.from === service.name).map((edge) => plainTarget(edge.to)).join(", ") || "nobody"}.</p>}
          </div>
        </div>
      </div>
      {limits && <Limits service={service} onClose={() => setLimits(false)} />}
    </>
  );
}
