import { describe, expect, it } from "vitest";
import { duration, fillDays, ms, percent, share } from "./format";
import { layoutMap } from "./map";
import { criticalSteps, findings, placeSteps } from "./trace";
import type { Edge, Step } from "./types";

const at = (ms: number) => `2027-01-04T08:00:00.${String(ms).padStart(3, "0")}Z`;
const step = (spanId: string, parentId: string | null, startMs: number, durationMs: number, more: Partial<Step> = {}) =>
  ({ spanId, parentId, service: spanId, name: spanId, kind: "Server", target: null, startedAt: at(startMs), durationMs, isError: false, error: null, usualMs: null, ...more }) as Step;

describe("a trace", () => {
  it("shows each step below the one that called it, with its own time", () => {
    const { rows, totalMs } = placeSteps([step("pay", "order", 30, 40), step("page", null, 0, 100), step("order", "page", 10, 80), step("mail", "order", 50, 30)]);
    expect(rows.map((row) => [row.spanId, row.depth])).toEqual([["page", 0], ["order", 1], ["pay", 2], ["mail", 2]]);
    // "pay" and "mail" overlap for 20 ms, and those count once.
    expect(rows[1]!.ownMs).toBeCloseTo(30);
    expect(totalMs).toBe(100);
  });
  it("still shows steps without a known parent and steps in a circle", () => {
    expect(placeSteps([step("a", "b", 0, 5), step("b", "a", 0, 5), step("c", "gone", 1, 5)]).rows).toHaveLength(3);
  });
  it("keeps the part of the time behind the milliseconds", () => {
    const { rows } = placeSteps([step("a", null, 0, 5), step("b", "a", 0, 1, { startedAt: "2027-01-04T08:00:00.0005Z" })]);
    expect(rows[1]!.startMs).toBeCloseTo(0.5);
  });
  it("finds the steps the request waited for", () => {
    const { rows } = placeSteps([step("page", null, 0, 100), step("fast", "page", 5, 20), step("slow", "page", 5, 90)]);
    expect([...criticalSteps(rows)]).toEqual(["page", "slow"]);
  });
  it("says where the error begins and who only passed it on", () => {
    const { rows, totalMs } = placeSteps([step("page", null, 0, 100, { isError: true }), step("pay", "page", 5, 60, { isError: true, error: "No answer" })]);
    expect(findings(rows, totalMs)).toEqual([expect.objectContaining({ title: "The error begins in pay", text: '"pay" failed: No answer. page only passed it on.', spanId: "pay" })]);
  });
  it("notices the same question again and again, and a step that is slower than usual", () => {
    const again = placeSteps([step("orders", null, 0, 100), ...Array.from({ length: 5 }, (_, index) => step(`q${index}`, "orders", 5 + index * 10, 8, { name: "SELECT items" }))]);
    expect(findings(again.rows, again.totalMs)[0]!.title).toContain("ran 5 times");
    const late = placeSteps([step("bank", null, 0, 300, { usualMs: 100 })]);
    expect(findings(late.rows, late.totalMs)[0]!.title).toContain("3 times slower");
    const usual = placeSteps([step("bank", null, 0, 110, { usualMs: 100 })]);
    expect(findings(usual.rows, usual.totalMs)).toEqual([]);
  });
});

describe("the map", () => {
  const edge = (from: string, to: string) => ({ from, to }) as Edge;
  const column = (edges: Edge[], names: string[] = []) => Object.fromEntries(layoutMap(names, edges, 100, 50).nodes.map((node) => [node.id, Math.floor(node.x / 100)]));
  it("puts everybody to the right of their callers", () => {
    expect(column([edge("shop", "orders"), edge("orders", "db"), edge("shop", "db")], ["alone"])).toEqual({ shop: 0, alone: 0, orders: 1, db: 2 });
  });
  it("ends with services that call each other, and with none", () => {
    expect(Object.keys(column([edge("a", "b"), edge("b", "a"), edge("a", "a")]))).toHaveLength(2);
    expect(layoutMap([], []).nodes).toEqual([]);
  });
});

describe("numbers", () => {
  it("are short but never better than the truth", () => {
    expect([ms(null), ms(3.14), ms(214), ms(3061), ms(12_340)]).toEqual(["–", "3.1 ms", "214 ms", "3.06 s", "12.3 s"]);
    expect([percent(0, 0), percent(10, 0), percent(100_000, 1)]).toEqual(["–", "100%", "99.99%"]);
    expect([share(0, 0), share(1, 100_000), share(1, 40), share(1, 2)]).toEqual(["–", "under 0.1%", "2.5%", "50%"]);
    expect(duration(at(0), "2027-01-05T10:00:00Z")).toBe("1 d 2 h");
  });
  it("show days without checks too", () => {
    expect(fillDays([{ day: "2027-01-01", checks: 3, failed: 1 }], 3, new Date("2027-01-02T23:00:00Z")).map((day) => [day.day, day.checks])).toEqual([["2026-12-31", 0], ["2027-01-01", 3], ["2027-01-02", 0]]);
  });
});
