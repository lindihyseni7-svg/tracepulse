import { useLayoutEffect, useRef, useState } from "react";
import { showHour, showSecond, showTime } from "../lib/format";
import { niceTop } from "./response-chart";

export type ChartPoint = { at: string; values: (number | null)[] };
export type ChartSeries = { name: string; fill: string; stroke: string; background: string };
const left = 56, right = 14, top = 14, bottom = 26;

export function useWidth(first = 700) {
  const box = useRef<HTMLDivElement>(null);
  const [width, setWidth] = useState(first);
  useLayoutEffect(() => {
    const observer = new ResizeObserver(([entry]) => { if (entry && entry.contentRect.width > 0) setWidth(entry.contentRect.width); });
    if (box.current) observer.observe(box.current);
    return () => observer.disconnect();
  }, []);
  return [box, width] as const;
}

/**
 * Lines or stacked bars over time, with the same reading help for both: point at it or use the arrow keys.
 * Marks are moments that explain a change, like a new version.
 */
export function TimeChart({ label, kind, from, to, bucketSeconds, points, series, show, marks = [], height = 210 }: {
  label: string; kind: "lines" | "bars"; from: string; to: string; bucketSeconds: number; points: ChartPoint[]; series: ChartSeries[]; show: (value: number) => string; marks?: { at: string; text: string }[]; height?: number;
}) {
  const [box, width] = useWidth();
  const [chosen, setChosen] = useState<number | null>(null);
  const start = Date.parse(from), end = Date.parse(to), half = bucketSeconds * 500;
  const highest = niceTop(Math.max(...points.map((point) => (kind === "bars" ? point.values.reduce<number>((sum, value) => sum + (value ?? 0), 0) : Math.max(...point.values.map((value) => value ?? 0)))), 0));
  const x = (time: number) => left + ((Math.min(end, Math.max(start, time)) - start) / (end - start)) * (width - left - right);
  const y = (value: number) => height - bottom - (value / highest) * (height - top - bottom);
  const middle = (point: ChartPoint) => x(Date.parse(point.at) + half);
  const tick = (time: number) => { const iso = new Date(time).toISOString(); return end - start <= 1_000_000 ? showSecond(iso).slice(0, 5) : end - start <= 90_000_000 ? showHour(iso) : showTime(iso).split(",")[0]!; };
  const point = chosen === null ? undefined : points[Math.min(chosen, points.length - 1)];
  const say = (item: ChartPoint) => `${showTime(item.at)}: ${series.map((line, index) => `${line.name} ${item.values[index] === null ? "none" : show(item.values[index]!)}`).join(", ")}`;
  const move = (step: number) => setChosen((now) => Math.min(points.length - 1, Math.max(0, (now ?? points.length) + step)));
  if (points.length === 0) return <p className="grid place-items-center text-muted" style={{ height }}>Nothing in this time.</p>;
  const bar = Math.max(2, Math.min(24, (bucketSeconds * 1000 * (width - left - right)) / (end - start) - 2));
  const shownMarks = marks.filter((mark) => Date.parse(mark.at) >= start && Date.parse(mark.at) <= end);

  return (
    <div>
      <div ref={box} className="relative">
        <svg viewBox={`0 0 ${width} ${height}`} width={width} height={height} className="touch-pan-y" role="slider" tabIndex={0} aria-label={label} aria-valuemin={1} aria-valuemax={points.length} aria-valuenow={(chosen ?? points.length - 1) + 1}
          aria-valuetext={say(point ?? points.at(-1)!)} onBlur={() => setChosen(null)} onPointerLeave={() => setChosen(null)}
          onKeyDown={(event) => { const step = { ArrowLeft: -1, ArrowRight: 1 }[event.key]; if (step) { event.preventDefault(); move(step); } }}
          onPointerMove={(event) => { const area = event.currentTarget.getBoundingClientRect(); const at = ((event.clientX - area.left) / area.width) * width; setChosen(points.reduce((best, item, index) => (Math.abs(middle(item) - at) < Math.abs(middle(points[best]!) - at) ? index : best), 0)); }}>
          {[0, 0.5, 1].map((part) => <g key={part}><line x1={left} x2={width - right} y1={y(highest * part)} y2={y(highest * part)} className="stroke-line" /><text x={left - 8} y={y(highest * part) + 4} textAnchor="end" className="fill-muted text-[11px]">{show(highest * part)}</text></g>)}
          {(width < 480 ? [0, 0.5, 1] : [0, 0.25, 0.5, 0.75, 1]).map((part) => <text key={part} x={left + part * (width - left - right)} y={height - 7} textAnchor={part === 0 ? "start" : part === 1 ? "end" : "middle"} className="fill-muted text-[11px]">{tick(start + part * (end - start))}</text>)}
          {shownMarks.map((mark) => <g key={mark.at + mark.text}><line x1={x(Date.parse(mark.at))} x2={x(Date.parse(mark.at))} y1={top} y2={height - bottom} className="stroke-ink" strokeDasharray="2 4" /><text x={x(Date.parse(mark.at)) + (x(Date.parse(mark.at)) > width * 0.75 ? -5 : 5)} y={top + 4} textAnchor={x(Date.parse(mark.at)) > width * 0.75 ? "end" : "start"} className="fill-ink text-[11px] font-semibold">{mark.text}</text></g>)}
          {kind === "bars" ? points.map((item, index) => {
            let base = height - bottom;
            return <g key={item.at} opacity={chosen !== null && chosen !== index ? 0.55 : 1}>{series.map((line, place) => {
              const value = item.values[place] ?? 0;
              if (value === 0) return null;
              const size = Math.max(2, (value / highest) * (height - top - bottom));
              base -= size;
              return <rect key={line.name} x={middle(item) - bar / 2} y={base} width={bar} height={Math.max(1.5, size - (place > 0 || series.length === 1 ? 0 : 2))} rx={Math.min(3, bar / 3)} className={line.fill} />;
            })}</g>;
          }) : series.map((line, place) => partsOf(points, place, bucketSeconds).map((part) => part.length === 1
            ? <circle key={line.name + part[0]!.at} cx={middle(part[0]!)} cy={y(part[0]!.values[place]!)} r={2.5} className={line.fill} />
            : <polyline key={line.name + part[0]!.at} points={part.map((item) => `${middle(item)},${y(item.values[place]!)}`).join(" ")} fill="none" strokeWidth={2} strokeLinejoin="round" strokeLinecap="round" className={line.stroke} />))}
          {point && kind === "lines" && <g pointerEvents="none"><line x1={middle(point)} x2={middle(point)} y1={top} y2={height - bottom} className="stroke-muted" strokeDasharray="3 3" />{series.map((line, place) => point.values[place] !== null && point.values[place] !== undefined && <circle key={line.name} cx={middle(point)} cy={y(point.values[place])} r={4.5} className={`${line.fill} stroke-panel`} strokeWidth={2} />)}</g>}
        </svg>
        {point && (
          <div aria-hidden className="pointer-events-none absolute top-0 z-10 w-max max-w-56 -translate-x-1/2 rounded-lg border border-line bg-panel px-3 py-2 text-sm shadow-lg" style={{ left: Math.min(width - 90, Math.max(90, middle(point))) }}>
            <p className="text-muted">{showTime(point.at)}</p>
            {series.map((line, place) => <p key={line.name} className="flex items-center justify-between gap-4"><span className="flex items-center gap-1.5"><span className={`size-2 rounded-full ${line.background}`} />{line.name}</span><span className="font-semibold tabular-nums">{point.values[place] === null || point.values[place] === undefined ? "–" : show(point.values[place])}</span></p>)}
          </div>
        )}
      </div>
      <div className="mt-2 flex flex-wrap items-start justify-between gap-x-6 gap-y-2 text-sm">
        {series.length > 1 && <p className="flex flex-wrap gap-x-4 gap-y-1 text-xs text-muted">{series.map((line) => <span key={line.name} className="flex items-center gap-1.5"><span className={kind === "lines" ? `h-0.5 w-4 ${line.background}` : `size-2.5 rounded-sm ${line.background}`} />{line.name}</span>)}</p>}
        <details className="min-w-0"><summary className="w-fit text-xs text-muted hover:text-ink">Show as a table</summary>
          <div className="mt-2 max-h-56 overflow-auto" tabIndex={0} role="region" aria-label={`${label} as a table`}><table className="text-left"><thead className="sticky top-0 bg-panel text-muted"><tr><th className="py-1 pr-6 font-medium">From</th>{series.map((line) => <th key={line.name} className="pr-6 font-medium">{line.name}</th>)}</tr></thead>
            <tbody>{points.toReversed().map((item) => <tr key={item.at} className="border-t border-line"><td className="py-1 pr-6">{showTime(item.at)}</td>{series.map((line, place) => <td key={line.name} className="pr-6 tabular-nums">{item.values[place] === null || item.values[place] === undefined ? "–" : show(item.values[place])}</td>)}</tr>)}</tbody></table></div>
        </details>
      </div>
    </div>
  );
}

/** Cuts a line where there is nothing to show. */
function partsOf(points: ChartPoint[], place: number, bucketSeconds: number) {
  const found: ChartPoint[][] = [];
  let last: ChartPoint | undefined;
  for (const point of points) {
    if (point.values[place] === null || point.values[place] === undefined) { last = undefined; continue; }
    if (last && Date.parse(point.at) - Date.parse(last.at) <= bucketSeconds * 3500) found.at(-1)!.push(point); else found.push([point]);
    last = point;
  }
  return found;
}

export function Spark({ values, className = "bg-p95" }: { values: number[]; className?: string }) {
  const highest = Math.max(1, ...values);
  return <span aria-hidden className="flex h-7 items-end gap-px">{values.map((value, index) => <span key={index} className={`min-w-0 flex-1 rounded-t-[1px] ${value ? className : "bg-line"}`} style={{ height: value ? `${Math.max(12, (value / highest) * 100)}%` : 2 }} />)}</span>;
}
