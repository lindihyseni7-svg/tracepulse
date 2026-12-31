import type { Day } from "./types";

const both = new Intl.DateTimeFormat("en-GB", { day: "numeric", month: "short", hour: "2-digit", minute: "2-digit" });
const date = new Intl.DateTimeFormat("en-GB", { day: "numeric", month: "short", year: "numeric", timeZone: "UTC" });
const exact = new Intl.DateTimeFormat("en-GB", { hour: "2-digit", minute: "2-digit", second: "2-digit" });
const hour = new Intl.DateTimeFormat("en-GB", { hour: "2-digit", minute: "2-digit" });
export const showTime = (iso: string) => both.format(new Date(iso));
export const showSecond = (iso: string) => exact.format(new Date(iso));
export const showHour = (iso: string) => hour.format(new Date(iso));
export const showDay = (iso: string) => date.format(new Date(iso));

export function ago(iso: string, now = Date.now()) {
  const seconds = Math.max(0, Math.round((now - Date.parse(iso)) / 1000));
  return seconds < 10 ? "just now" : seconds < 60 ? `${seconds} s ago` : seconds < 3600 ? `${Math.floor(seconds / 60)} min ago` : seconds < 86400 ? `${Math.floor(seconds / 3600)} h ago` : `${Math.floor(seconds / 86400)} d ago`;
}

export function duration(from: string, to: string | null, now = Date.now()) {
  const minutes = Math.floor(((to ? Date.parse(to) : now) - Date.parse(from)) / 60_000);
  return minutes < 1 ? "less than a minute" : minutes < 60 ? `${minutes} min` : minutes < 1440 ? `${Math.floor(minutes / 60)} h ${minutes % 60} min` : `${Math.floor(minutes / 1440)} d ${Math.floor((minutes % 1440) / 60)} h`;
}

/** Short enough for a small space, and exact enough for the size of the number. */
export const ms = (value: number | null) => (value === null ? "–" : value >= 10_000 ? `${(value / 1000).toFixed(1)} s` : value >= 1000 ? `${(value / 1000).toFixed(2)} s` : value >= 10 || value === 0 ? `${Math.round(value)} ms` : `${value.toFixed(1)} ms`);
export const count = (value: number) => (value >= 10_000 ? `${(value / 1000).toFixed(1)}k` : value.toLocaleString("en-GB"));
export const share = (part: number, whole: number) => (whole === 0 ? "–" : part === 0 ? "0%" : part / whole < 0.001 ? "under 0.1%" : `${((part / whole) * 100).toFixed(part / whole < 0.1 ? 1 : 0)}%`);
/** "db:postgresql" is how the server writes a target. People read "postgresql". */
export const plainTarget = (name: string) => name.replace(/^(db|queue|web):/, "");
export const plural = (value: number, one: string, many = `${one}s`) => `${count(value)} ${value === 1 ? one : many}`;

/** Never rounds up to 100 when something failed. */
export function percent(checks: number, failed: number) {
  if (checks === 0) return "–";
  if (failed === 0) return "100%";
  return `${(Math.floor(((checks - failed) / checks) * 10_000) / 100).toFixed(2)}%`;
}

export const uptime = (days: Day[]) => percent(days.reduce((sum, day) => sum + day.checks, 0), days.reduce((sum, day) => sum + day.failed, 0));

/** The last days one by one, also those without checks. */
export function fillDays(days: Day[], count: number, today = new Date()): Day[] {
  const known = new Map(days.map((day) => [day.day, day]));
  return Array.from({ length: count }, (_, index) => {
    const day = new Date(Date.UTC(today.getUTCFullYear(), today.getUTCMonth(), today.getUTCDate() - (count - 1 - index))).toISOString().slice(0, 10);
    return known.get(day) ?? { day, checks: 0, failed: 0 };
  });
}

export const intervals = [[60, "Every minute"], [300, "Every 5 minutes"], [900, "Every 15 minutes"], [1800, "Every 30 minutes"], [3600, "Every hour"], [21600, "Every 6 hours"], [86400, "Once a day"]] as const;
export const everyText = (seconds: number) => intervals.find(([value]) => value === seconds)?.[1].toLowerCase() ?? `every ${seconds} s`;
