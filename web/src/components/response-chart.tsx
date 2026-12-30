import { useLayoutEffect, useRef, useState } from "react";
import { ms, showHour, showTime } from "../lib/format";
import type { Point, Series } from "../lib/types";

const height = 240, left = 52, right = 12, top = 12, bottom = 28;

/** A round number above the highest value, so the lines of the grid are easy to read. */
export function niceTop(highest: number) {
  const step = 10 ** Math.floor(Math.log10(Math.max(highest, 10)));
  return [1, 2, 4, 5, 8, 10].map((factor) => factor * step).find((value) => value >= highest) ?? highest;
}

/** Cuts the line where there are no times, instead of drawing over the gap. */
export function parts(points: Point[], bucketSeconds: number) {
  const found: Point[][] = [];
  let last: Point | undefined;
  for (const point of points) {
    if (point.averageMs === null) { last = undefined; continue; }
    if (last && Date.parse(point.at) - Date.parse(last.at) <= bucketSeconds * 1500) found.at(-1)!.push(point);
    else found.push([point]);
    last = point;
  }
  return found;
}

export function ResponseChart({ series }: { series: Series }) {
  const [chosen, setChosen] = useState<number | null>(null);
  const box = useRef<HTMLDivElement>(null);
  const [width, setWidth] = useState(760);
  // Drawn in the real width, so the text stays readable on a phone.
  useLayoutEffect(() => {
    const observer = new ResizeObserver(([entry]) => { if (entry && entry.contentRect.width > 0) setWidth(entry.contentRect.width); });
    if (box.current) observer.observe(box.current);
    return () => observer.disconnect();
  }, []);
  const { points } = series;
  if (points.length === 0) return <p className="grid h-60 place-items-center text-muted">No checks in this time yet.</p>;
  const from = Date.parse(series.from), to = Date.parse(series.to);
  const highest = niceTop(Math.max(...points.map((point) => point.averageMs ?? 0)));
  const x = (point: Point) => left + (Math.min(to, Math.max(from, Date.parse(point.at) + series.bucketSeconds * 500)) - from) / (to - from) * (width - left - right);
  const y = (value: number) => height - bottom - (value / highest) * (height - top - bottom);
  const time = (iso: string) => (series.range === "24h" ? showHour(iso) : showTime(iso).split(",")[0]!);
  const point = chosen === null ? undefined : points[chosen];
  const move = (step: number) => setChosen((now) => Math.min(points.length - 1, Math.max(0, (now ?? points.length) + step)));
  const say = (item: Point) => `${showTime(item.at)}: ${item.averageMs === null ? "no answer" : ms(item.averageMs)}${item.failed ? `, ${item.failed} of ${item.checks} checks failed` : ""}`;

  return (
    <div ref={box} className="relative">
      <svg
        viewBox={`0 0 ${width} ${height}`} width={width} height={height} className="touch-pan-y" role="slider" tabIndex={0} aria-label="Response time" aria-valuemin={1} aria-valuemax={points.length} aria-valuenow={(chosen ?? points.length - 1) + 1}
        aria-valuetext={say(point ?? points.at(-1)!)}
        onKeyDown={(event) => { const step = { ArrowLeft: -1, ArrowRight: 1 }[event.key]; if (step) { event.preventDefault(); move(step); } }}
        onBlur={() => setChosen(null)} onPointerLeave={() => setChosen(null)}
        onPointerMove={(event) => {
          const area = event.currentTarget.getBoundingClientRect();
          const at = ((event.clientX - area.left) / area.width) * width;
          setChosen(points.reduce((best, item, index) => (Math.abs(x(item) - at) < Math.abs(x(points[best]!) - at) ? index : best), 0));
        }}
      >
        {[0, 0.5, 1].map((part) => (
          <g key={part}><line x1={left} x2={width - right} y1={y(highest * part)} y2={y(highest * part)} className="stroke-line" /><text x={left - 8} y={y(highest * part) + 4} textAnchor="end" className="fill-muted text-[11px]">{highest * part} ms</text></g>
        ))}
        {(width < 500 ? [0, 0.5, 1] : [0, 0.25, 0.5, 0.75, 1]).map((part) => <text key={part} x={left + part * (width - left - right)} y={height - 8} textAnchor={part === 0 ? "start" : part === 1 ? "end" : "middle"} className="fill-muted text-[11px]">{time(new Date(from + part * (to - from)).toISOString())}</text>)}
        {parts(points, series.bucketSeconds).map((part) => part.length === 1
          ? <circle key={part[0]!.at} cx={x(part[0]!)} cy={y(part[0]!.averageMs!)} r={2.5} className="fill-series" />
          : <polyline key={part[0]!.at} points={part.map((item) => `${x(item)},${y(item.averageMs!)}`).join(" ")} fill="none" strokeWidth={2} strokeLinejoin="round" strokeLinecap="round" className="stroke-series" />)}
        {points.filter((item) => item.failed > 0).map((item) => <path key={item.at} d={`M${x(item)} ${height - bottom - 9}l5 9h-10z`} className="fill-down stroke-panel" strokeWidth={1} />)}
        {point && <g pointerEvents="none"><line x1={x(point)} x2={x(point)} y1={top} y2={height - bottom} className="stroke-muted" strokeDasharray="3 3" />{point.averageMs !== null && <circle cx={x(point)} cy={y(point.averageMs)} r={5} className="fill-series stroke-panel" strokeWidth={2} />}</g>}
      </svg>
      {point && (
        <div aria-hidden className="pointer-events-none absolute top-0 z-10 w-max max-w-52 -translate-x-1/2 rounded-lg border border-line bg-panel px-3 py-2 text-sm shadow-lg" style={{ left: `${Math.min(width < 500 ? 72 : 88, Math.max(width < 500 ? 28 : 12, (x(point) / width) * 100))}%` }}>
          <p className="text-muted">{showTime(point.at)}</p><p className="font-mono font-semibold">{point.averageMs === null ? "No answer" : ms(point.averageMs)}</p>
          {point.failed > 0 && <p className="text-down">{point.failed} of {point.checks} failed</p>}
        </div>
      )}
      <p className="mt-2 flex flex-wrap gap-x-5 gap-y-1 text-xs text-muted"><span className="flex items-center gap-1.5"><span className="h-0.5 w-4 bg-series" />Average time of an answer</span><span className="flex items-center gap-1.5"><svg width="10" height="9" aria-hidden><path d="M5 0l5 9H0z" className="fill-down" /></svg>Checks failed</span></p>
      <details className="mt-3 text-sm"><summary className="w-fit text-muted hover:text-ink">Show as a table</summary>
        <div className="mt-2 max-h-64 overflow-auto" tabIndex={0} role="region" aria-label="Response times as a table"><table className="w-full text-left"><thead className="sticky top-0 bg-panel text-muted"><tr><th className="py-1 font-medium">From</th><th className="font-medium">Average</th><th className="font-medium">Failed</th></tr></thead>
          <tbody>{points.toReversed().map((item) => <tr key={item.at} className="border-t border-line"><td className="py-1">{showTime(item.at)}</td><td className="font-mono">{ms(item.averageMs)}</td><td>{item.failed} of {item.checks}</td></tr>)}</tbody></table></div>
      </details>
    </div>
  );
}
