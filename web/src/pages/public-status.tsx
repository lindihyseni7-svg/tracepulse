import { CircleAlert, CircleCheck, CircleDashed } from "lucide-react";
import cape from "../images/cape.webp";
import { useParams } from "react-router";
import { IncidentList } from "../components/incident-list";
import { UptimeBars } from "../components/uptime-bars";
import { Loading, Logo, PageHead, Panel, Problem, StateMark } from "../components/ui";
import { ApiError, useLive } from "../lib/api";
import { ago, showTime, uptime } from "../lib/format";
import type { PublicStatus } from "../lib/types";
import { NotFound } from "./not-found";

export function PublicStatusPage() {
  const { slug = "" } = useParams();
  const status = useLive<PublicStatus>(`/public/status/${encodeURIComponent(slug)}`);
  if (status.isPending) return <main className="mx-auto max-w-3xl px-5"><Loading /></main>;
  if (!status.data) return status.error instanceof ApiError && status.error.status === 404 ? <NotFound /> : <main className="mx-auto max-w-3xl px-5 py-20"><Problem error={status.error} /></main>;
  const { title, description, isDemo, checkedAt, monitors, incidents, works } = status.data;
  const down = monitors.filter((monitor) => monitor.state === "Down").length;
  const known = monitors.some((monitor) => monitor.state === "Up");
  const [Icon, text, color] = down > 0 ? [CircleAlert, down === monitors.length ? "Nothing works at the moment" : `${down} of ${monitors.length} services ${down === 1 ? "is" : "are"} down`, "bg-down-soft text-down"] as const : known ? [CircleCheck, "Everything works", "bg-up/15 text-ink"] as const : [CircleDashed, "No checks at the moment", "bg-sunk text-muted"] as const;
  return (
    <><img src={cape} alt="" className="h-40 w-full object-cover object-[50%_35%] sm:h-52" /><main className="mx-auto max-w-3xl px-5 py-10">
      {isDemo && <p className="mb-8 rounded-lg bg-late-soft px-4 py-2.5 text-sm text-late">This is an example. The shop does not exist, and its history is made up.</p>}
      <PageHead title={title}>{description}</PageHead>
      <p role="status" className={`flex items-center gap-3 rounded-xl px-6 py-5 text-xl font-bold ${color}`}><Icon size={26} aria-hidden />{text}</p>
      <div className="mt-6 space-y-6">
        <Panel><ul className="divide-y divide-line">{monitors.map((monitor, index) => <li key={index} className="p-5"><div className="mb-3 flex flex-wrap items-center justify-between gap-3"><h2 className="font-bold">{monitor.name}</h2><span className="flex items-center gap-4"><span className="text-sm font-semibold tabular-nums">{uptime(monitor.days)}</span><StateMark state={monitor.state} /></span></div><UptimeBars days={monitor.days} /></li>)}</ul></Panel>
        {works.length > 0 && <Panel title="Planned work"><ul className="divide-y divide-line pt-2">{works.map((work, index) => <li key={index} className="px-5 py-4"><p className="font-semibold">{work.title}</p><p className="text-sm text-muted">{showTime(work.startsAt)} to {showTime(work.endsAt)}{work.monitorNames.length > 0 && `, ${work.monitorNames.join(", ")}`}</p></li>)}</ul></Panel>}
        <Panel title="Last 14 days"><IncidentList items={incidents} empty="Nothing went down." /></Panel>
      </div>
      <footer className="mt-10 flex flex-wrap items-center justify-between gap-3 text-sm text-muted"><p>{checkedAt ? `Checked ${ago(checkedAt)}` : "Not checked yet"}</p><Logo /></footer>
    </main></>
  );
}
