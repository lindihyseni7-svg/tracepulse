import { CircleAlert, CircleCheck } from "lucide-react";
import { Link } from "react-router";
import { duration, showTime } from "../lib/format";

export function IncidentList({ items, empty }: { items: { id?: string; monitorId?: string; monitorName: string; startedAt: string; resolvedAt: string | null; cause?: string }[]; empty: string }) {
  if (items.length === 0) return <p className="px-5 py-8 text-muted">{empty}</p>;
  return (
    <ul className="divide-y divide-line">
      {items.map((item) => (
        <li key={item.id ?? item.monitorName + item.startedAt} className="flex gap-3 px-5 py-4">
          {item.resolvedAt ? <CircleCheck size={20} className="mt-0.5 shrink-0 text-up" aria-hidden /> : <CircleAlert size={20} className="mt-0.5 shrink-0 text-down" aria-hidden />}
          <div className="min-w-0 flex-1">
            <p className="font-semibold">{item.monitorId ? <Link to={`/monitors/${item.monitorId}`} className="hover:underline">{item.monitorName}</Link> : item.monitorName}{item.resolvedAt ? " was down" : " is down"}</p>
            {item.cause && <p className="break-words text-sm text-muted">{item.cause}</p>}
          </div>
          <p className="shrink-0 text-right text-sm"><span className="font-semibold">{item.resolvedAt ? duration(item.startedAt, item.resolvedAt) : `for ${duration(item.startedAt, null)}`}</span><br /><span className="text-muted">{showTime(item.startedAt)}</span></p>
        </li>
      ))}
    </ul>
  );
}
