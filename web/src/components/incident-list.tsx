import { CircleAlert, CircleCheck } from "lucide-react";
import { Link } from "react-router";
import { duration, showTime } from "../lib/format";

type Item = { id?: string; subject?: string; monitorName?: string; monitorId?: string | null; startedAt: string; resolvedAt: string | null; cause?: string; assignee?: string | null };

export function IncidentList({ items, empty }: { items: Item[]; empty: string }) {
  if (items.length === 0) return <p className="px-5 pt-2 pb-6 text-muted">{empty}</p>;
  return (
    <ul className="divide-y divide-line pt-2">
      {items.map((item) => {
        const name = item.subject ?? item.monitorName;
        const isService = item.subject !== undefined && !item.monitorId;
        return (
          <li key={item.id ?? `${name}${item.startedAt}`} className={`relative flex gap-3 px-5 py-4 ${item.id ? "hover:bg-sunk/50" : ""}`}>
            {item.resolvedAt ? <CircleCheck size={20} className="mt-0.5 shrink-0 text-up" aria-hidden /> : <CircleAlert size={20} className="mt-0.5 shrink-0 text-down" aria-hidden />}
            <div className="min-w-0 flex-1">
              <p className="font-semibold">{item.id ? <Link to={`/incidents/${item.id}`} className="after:absolute after:inset-0">{name}{isService ? item.resolvedAt ? " had a problem" : " has a problem" : item.resolvedAt ? " was down" : " is down"}</Link> : <>{name}{item.resolvedAt ? " was down" : " is down"}</>}</p>
              {item.cause && <p className="text-sm break-words text-muted">{item.cause}</p>}
              {item.assignee && !item.resolvedAt && <p className="mt-1 text-sm">{item.assignee} takes care of it</p>}
            </div>
            <p className="shrink-0 text-right text-sm"><span className="font-semibold">{item.resolvedAt ? duration(item.startedAt, item.resolvedAt) : `for ${duration(item.startedAt, null)}`}</span><br /><span className="text-muted">{showTime(item.startedAt)}</span></p>
          </li>
        );
      })}
    </ul>
  );
}
