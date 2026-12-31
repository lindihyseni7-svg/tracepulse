import type { Step } from "./types";

export type Placed = Step & { depth: number; startMs: number; ownMs: number; children: Placed[]; isOrigin: boolean };

/** Puts the steps under each other, as they called one another. A step whose parent never arrived begins a new branch. */
export function placeSteps(steps: Step[]): { rows: Placed[]; totalMs: number } {
  const begin = Math.min(...steps.map((step) => Date.parse(step.startedAt)));
  // The browser cuts times to milliseconds, so the part behind them is added by hand.
  const micro = (iso: string) => Number(`0.${/\.\d{3}(\d+)/.exec(iso)?.[1] ?? "0"}`);
  const first = Math.min(...steps.map((step) => Date.parse(step.startedAt) - begin + micro(step.startedAt)));
  const placed = new Map(steps.map((step) => [step.spanId, { ...step, depth: 0, startMs: Date.parse(step.startedAt) - begin + micro(step.startedAt) - first, ownMs: step.durationMs, children: [] as Placed[], isOrigin: false }]));
  const roots: Placed[] = [];
  for (const step of placed.values()) {
    const parent = step.parentId ? placed.get(step.parentId) : undefined;
    if (parent && parent !== step) parent.children.push(step); else roots.push(step);
  }
  const rows: Placed[] = [];
  const add = (step: Placed, depth: number) => {
    if (rows.includes(step)) return;
    step.depth = depth;
    step.children.sort((a, b) => a.startMs - b.startMs);
    step.ownMs = Math.max(0, step.durationMs - covered(step));
    step.isOrigin = step.isError && !step.children.some((child) => child.isError);
    rows.push(step);
    for (const child of step.children) add(child, depth + 1);
  };
  for (const root of roots.sort((a, b) => a.startMs - b.startMs)) add(root, 0);
  // Broken data can name each other as the parent. They are still shown.
  for (const step of placed.values()) add(step, 0);
  return { rows, totalMs: Math.max(...rows.map((step) => step.startMs + step.durationMs), 0.001) };
}

/** Steps below can overlap, so the covered time counts and not their sum. */
function covered(step: Placed) {
  let end = step.startMs, sum = 0;
  for (const child of step.children) {
    const from = Math.max(end, child.startMs), to = Math.min(step.startMs + step.durationMs, child.startMs + child.durationMs);
    if (to > from) { sum += to - from; end = to; }
  }
  return sum;
}

/** The steps that decided how long the request took: from the end backwards, always the step that was waited for. */
export function criticalSteps(rows: Placed[]): Set<string> {
  const found = new Set<string>();
  const walk = (step: Placed) => {
    found.add(step.spanId);
    let end = step.startMs + step.durationMs;
    for (const child of step.children.toSorted((a, b) => b.startMs + b.durationMs - (a.startMs + a.durationMs))) {
      if (child.startMs + child.durationMs <= end + 0.001) { walk(child); end = child.startMs; }
    }
  };
  const root = rows[0];
  if (root) walk(root);
  return found;
}

export type Finding = { tone: "bad" | "late"; title: string; text: string; spanId: string };

/** What a person would notice in this trace. Every rule is simple, so its reason can be shown. */
export function findings(rows: Placed[], totalMs: number): Finding[] {
  const found: Finding[] = [];
  const origin = rows.filter((step) => step.isOrigin).sort((a, b) => a.startMs + a.durationMs - (b.startMs + b.durationMs))[0];
  if (origin) {
    const above = new Set(rows.filter((step) => step.isError && step.service !== origin.service).map((step) => step.service));
    found.push({ tone: "bad", title: `The error begins in ${origin.service}`, text: `"${origin.name}" failed: ${origin.error ?? "no reason given"}.${above.size > 0 ? ` ${[...above].join(" and ")} only passed it on.` : ""}`, spanId: origin.spanId });
  }
  const slow = rows.filter((step) => step.usualMs !== null && step.ownMs > step.usualMs * 2 && step.ownMs - step.usualMs > Math.max(20, totalMs * 0.1)).sort((a, b) => b.ownMs - a.ownMs)[0];
  if (slow) found.push({ tone: "late", title: `"${slow.name}" was ${Math.round(slow.durationMs / slow.usualMs!)} times slower than usual`, text: `It took ${Math.round(slow.durationMs)} ms in ${slow.service}. Half of its calls in the last day needed at most ${slow.usualMs!.toFixed(slow.usualMs! < 10 ? 1 : 0)} ms.`, spanId: slow.spanId });
  for (const step of rows) {
    const same = Map.groupBy(step.children, (child) => child.name);
    for (const [name, calls] of same) if (calls.length >= 5) found.push({ tone: "late", title: `"${name}" ran ${calls.length} times in a row`, text: `${step.service} asks once for each entry, which took ${Math.round(calls.reduce((sum, call) => sum + call.durationMs, 0))} ms together. One question for all of them is usually faster.`, spanId: calls[0]!.spanId });
  }
  return found;
}
