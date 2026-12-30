import { useState, useSyncExternalStore } from "react";
import { fillDays, percent, showDay, uptime } from "../lib/format";
import type { Day } from "../lib/types";

const phone = window.matchMedia("(max-width: 639px)");
const watchPhone = (changed: () => void) => { phone.addEventListener("change", changed); return () => phone.removeEventListener("change", changed); };

const say = (day: Day) => (day.checks === 0 ? "No checks" : day.failed === 0 ? `All ${day.checks} checks worked` : `${day.failed} of ${day.checks} checks failed`);

/**
 * One bar for each day: 90, or 30 on a phone, where more would be too thin. A day with failures is shorter and has a red foot, so it can be told apart without colors.
 * Point at a bar, or use the arrow keys, to read one day.
 */
export function UptimeBars({ days, tall = false }: { days: Day[]; tall?: boolean }) {
  const count = useSyncExternalStore(watchPhone, () => phone.matches) ? 30 : 90;
  const all = fillDays(days, count);
  const [chosen, setChosen] = useState<number | null>(null);
  const day = chosen === null ? undefined : all[chosen];
  const move = (step: number) => setChosen((now) => Math.min(count - 1, Math.max(0, (now ?? count) + step)));
  return (
    <div>
      <div
        role="slider" tabIndex={0} aria-label={`Uptime in the last ${count} days`} aria-valuemin={1} aria-valuemax={count} aria-valuenow={(chosen ?? count - 1) + 1}
        aria-valuetext={day ? `${showDay(day.day)}: ${say(day)}` : `${uptime(all)} in ${count} days`}
        onKeyDown={(event) => { const step = { ArrowLeft: -1, ArrowRight: 1 }[event.key]; if (step) { event.preventDefault(); move(step); } }}
        onBlur={() => setChosen(null)} onPointerLeave={() => setChosen(null)}
        onPointerMove={(event) => { const box = event.currentTarget.getBoundingClientRect(); setChosen(Math.min(count - 1, Math.max(0, Math.floor(((event.clientX - box.left) / box.width) * count)))); }}
        className={`flex items-end gap-[2px] rounded ${tall ? "h-10" : "h-7"}`}
      >
        {all.map((item, index) => {
          const share = item.checks ? item.failed / item.checks : 0;
          return (
            <span key={item.day} className={`flex min-w-0 flex-1 flex-col justify-end overflow-hidden rounded-[2px] ${chosen !== null && chosen !== index ? "opacity-50" : ""} ${item.checks === 0 ? "h-1.5 bg-line" : share > 0 ? "h-[78%] gap-[2px]" : "h-full bg-up"}`}>
              {share > 0 && <><span className="min-h-0 flex-1 bg-up" /><span className="bg-down" style={{ height: `${Math.max(30, share * 100)}%` }} /></>}
            </span>
          );
        })}
      </div>
      <p className="mt-1.5 flex justify-between gap-3 text-xs text-muted" aria-hidden>
        {day ? <><span className="font-semibold text-ink">{showDay(day.day)}</span><span>{say(day)}{day.checks > 0 && `, ${percent(day.checks, day.failed)}`}</span></> : <><span>{count} days ago</span><span>Today</span></>}
      </p>
    </div>
  );
}
