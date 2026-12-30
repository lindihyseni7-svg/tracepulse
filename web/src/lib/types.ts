export type State = "Pending" | "Up" | "Down";
export type Day = { day: string; checks: number; failed: number };
export type MonitorSettings = { name: string; url: string; method: "GET" | "HEAD"; intervalSeconds: number; timeoutSeconds: number; expectedStatus: number | null; keyword: string | null };
export type Monitor = MonitorSettings & {
  id: string; isPaused: boolean; state: State; nextCheckAt: string; lastCheckedAt: string | null; lastResponseMs: number | null; lastError: string | null;
  certificateExpiresAt: string | null; days: Day[];
};
export type Range = "24h" | "7d" | "30d";
export type Point = { at: string; checks: number; failed: number; averageMs: number | null };
export type Series = { range: Range; bucketSeconds: number; from: string; to: string; checks: number; failed: number; averageMs: number | null; p95Ms: number | null; points: Point[] };
export type Check = { checkedAt: string; isUp: boolean; statusCode: number | null; responseMs: number; error: string | null };
export type Incident = { id: string; monitorId: string; monitorName: string; startedAt: string; resolvedAt: string | null; cause: string };
export type StatusPageSettings = { title: string; slug: string; description: string | null; monitorIds: string[] };
export type StatusPage = StatusPageSettings & { id: string };
export type PublicStatus = {
  title: string; description: string | null; isDemo: boolean; checkedAt: string | null;
  monitors: { name: string; state: State | "Paused"; days: Day[] }[]; incidents: { monitorName: string; startedAt: string; resolvedAt: string | null }[];
};
export type Me = { name: string; email: string | null; isDemo: boolean; emailConfirmed: boolean; emailAlerts: boolean; webhookUrl: string | null; canSendEmail: boolean; mostMonitors: number };
