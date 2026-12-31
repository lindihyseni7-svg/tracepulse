import { ArrowDown, ArrowRight, Database, Globe, Inbox } from "lucide-react";
import { ms, plainTarget } from "../lib/format";
import type { PathStep } from "../lib/types";

/** The way of a request through the services, ending where it broke. Steps inside the same service are one stop. */
export function RequestPath({ path }: { path: PathStep[] }) {
  const stops: { name: string; steps: PathStep[]; target: string | null }[] = [];
  for (const step of path) { const last = stops.at(-1); if (last?.name === step.service) last.steps.push(step); else stops.push({ name: step.service, steps: [step], target: null }); }
  const end = path.at(-1)!;
  if (end.target) stops.push({ name: plainTarget(end.target), steps: [], target: end.target });
  return (
    <ol className="flex flex-col gap-2 md:flex-row md:items-stretch">
      {stops.map((stop, index) => {
        const isOrigin = stop.name === end.service && !stop.target, entry = stop.steps[0], Icon = stop.target?.startsWith("db:") ? Database : stop.target?.startsWith("queue:") ? Inbox : Globe;
        return (
          <li key={index} className="rise flex min-w-0 flex-1 flex-col items-center gap-2 md:flex-row" style={{ animationDelay: `${index * 0.14}s` }}>
            {index > 0 && <><ArrowRight size={18} className="hidden shrink-0 text-down md:block" aria-hidden /><ArrowDown size={18} className="text-down md:hidden" aria-hidden /></>}
            <div className={`h-full w-full min-w-0 rounded-xl border p-3.5 ${isOrigin ? "border-down bg-down-soft" : stop.target ? "border-dashed border-muted/60" : "border-line bg-panel"}`}>
              <p className={`flex items-center gap-1.5 font-bold ${isOrigin ? "text-down" : ""}`}>{stop.target && <Icon size={15} className="shrink-0" aria-hidden />}<span className="truncate">{stop.name}</span></p>
              {entry && <p className="mt-0.5 truncate text-xs text-muted" title={entry.name}>{entry.name}</p>}
              <p className={`mt-2 text-xs font-semibold ${isOrigin ? "text-down" : "text-muted"}`}>{stop.target ? "does not send traces" : isOrigin ? "it begins here" : "passed the error on"}{entry && <span className="font-normal">, {ms(entry.durationMs)}</span>}</p>
            </div>
          </li>
        );
      })}
    </ol>
  );
}
