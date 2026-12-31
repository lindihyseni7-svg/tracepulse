export type State = "Pending" | "Up" | "Down";
export type Role = "Viewer" | "Responder" | "Owner";
export type Kind = "Http" | "Dns" | "Certificate" | "Heartbeat" | "Tests";
export type Day = { day: string; checks: number; failed: number };
export type MonitorSettings = {
  kind: Kind; name: string; url: string; method: "GET" | "HEAD"; intervalSeconds: number; timeoutSeconds: number; expectedStatus: number | null; keyword: string | null;
  service: string | null; recordType: string | null; warnDays: number; graceSeconds: number; collectionId: string | null;
};
export type Monitor = MonitorSettings & {
  id: string; isPaused: boolean; isPlanned: boolean; state: State; nextCheckAt: string; lastCheckedAt: string | null; lastResponseMs: number | null; lastError: string | null;
  certificateExpiresAt: string | null; days: Day[]; beatPath: string | null; incidentId: string | null;
};
export type Range = "24h" | "7d" | "30d";
export type Point = { at: string; checks: number; failed: number; averageMs: number | null };
export type Series = { range: Range; bucketSeconds: number; from: string; to: string; checks: number; failed: number; averageMs: number | null; p95Ms: number | null; points: Point[] };
export type Check = { checkedAt: string; isUp: boolean; statusCode: number | null; responseMs: number; error: string | null; traceId: string | null };

export type Incident = { id: string; monitorId: string | null; subject: string; service: string | null; startedAt: string; resolvedAt: string | null; cause: string; acknowledgedAt: string | null; assignee: string | null };
export type PathStep = { service: string; name: string; target: string | null; durationMs: number; isError: boolean };
export type Release = { service: string; version: string; firstSeenAt: string };
export type IncidentDetail = {
  incident: Incident; assigneeId: string | null;
  steps: { at: string; step: "Opened" | "Alerted" | "Acknowledged" | "Assigned" | "Note" | "Changed" | "Resolved"; who: string | null; text: string | null }[];
  alerts: { channel: "Email" | "Webhook"; recovered: boolean; sentAt: string | null; nextAttemptAt: string | null; lastError: string | null }[];
  suspects: { service: string; name: string; target: string | null; error: string | null; traces: number; ofTraces: number; traceId: string; path: PathStep[] }[];
  affected: { service: string; requests: number; errors: number }[]; releases: Release[]; checks: { checkedAt: string; error: string | null; traceId: string | null }[];
};

export type Span = "15m" | "1h" | "6h" | "24h" | "3d";
export type Service = {
  name: string; lastSeenAt: string; version: string | null; requests: number; errors: number; perMinute: number; p50Ms: number | null; p95Ms: number | null; p99Ms: number | null;
  incidentId: string | null; traffic: number[]; maxErrorPercent: number; maxP95Ms: number | null;
};
export type Edge = { from: string; to: string; calls: number; errors: number; p95Ms: number };
export type ServiceMap = { from: string; to: string; services: Service[]; edges: Edge[] };
export type ServicePoint = { at: string; requests: number; errors: number; p50Ms: number | null; p95Ms: number | null; p99Ms: number | null };
export type ServiceDetail = {
  service: Service; from: string; to: string; bucketSeconds: number; points: ServicePoint[];
  operations: { name: string; kind: StepKind; requests: number; errors: number; p50Ms: number; p95Ms: number; totalMs: number }[];
  errors: { text: string; name: string; count: number; lastAt: string; traceId: string }[]; releases: Release[]; edges: Edge[];
};

export type StepKind = "Internal" | "Server" | "Client" | "Producer" | "Consumer";
export type TraceRow = { traceId: string; startedAt: string; durationMs: number; steps: number; errors: number; service: string; name: string; services: string[] };
export type Attributes = { values?: Record<string, unknown>; events?: { name: string; afterMs: number; values: Record<string, unknown> }[] };
export type Step = {
  spanId: string; parentId: string | null; service: string; name: string; kind: StepKind; target: string | null; startedAt: string; durationMs: number; isError: boolean; error: string | null;
  usualMs: number | null; attributes: Attributes | null;
};
export type LogLine = { id: number; at: string; service: string; severity: number; text: string; traceId: string | null; spanId: string | null; attributes: Attributes | null };
export type Trace = { traceId: string; steps: Step[]; logs: LogLine[]; isCut: boolean };
export type LogPage = { from: string; to: string; bucketSeconds: number; lines: LogLine[]; counts: { at: string; errors: number; warnings: number; others: number }[] };

export type GoalSettings = { name: string; kind: "Available" | "Fast"; monitorId: string | null; service: string | null; withinMs: number | null; target: number; days: number };
export type Goal = GoalSettings & { id: string; monitorName: string | null; total: number; bad: number; budgetLeft: number | null; burnRate: number | null; history: { day: string; total: number; bad: number }[] };

export type Variable = { name: string; value: string | null; isSecret: boolean };
export type Environment = { name: string; baseUrl: string; variables: Variable[] };
export type Expect = { what: "status" | "time" | "header" | "text" | "json"; path: string | null; how: "is" | "contains" | "exists" | "below"; value: string | null };
export type ApiStep = { name: string; method: string; path: string; headers: { name: string; value: string }[]; body: string | null; expect: Expect[]; keep: { name: string; path: string }[] };
export type Run = { id: string; startedAt: string; environment: string; passed: number; failed: number; durationMs: number };
export type CollectionRow = { id: string; name: string; steps: number; lastRun: Run | null };
export type CollectionSettings = { name: string; environments: Environment[]; steps: ApiStep[] };
export type Collection = CollectionSettings & { id: string; runs: Run[] };
export type StepResult = { name: string; method: string; url: string; status: number | null; ms: number; ok: boolean; error: string | null; checks: { text: string; ok: boolean; found: string | null }[]; body: string | null; traceId: string };

export type StatusPageSettings = { title: string; slug: string; description: string | null; monitorIds: string[] };
export type StatusPage = StatusPageSettings & { id: string };
export type Work = { id: string; title: string; startsAt: string; endsAt: string; monitorIds: string[] };
export type PublicStatus = {
  title: string; description: string | null; isDemo: boolean; checkedAt: string | null;
  monitors: { name: string; state: State | "Paused"; days: Day[] }[]; incidents: { monitorName: string; startedAt: string; resolvedAt: string | null }[];
  works: { title: string; startsAt: string; endsAt: string; monitorNames: string[] }[];
};
export type Team = { name: string; members: { id: string; name: string; email: string | null; role: Role; createdAt: string }[]; audit: { at: string; who: string; text: string }[] };
export type IntakeState = { today: number; mostPerDay: number; hasTraces: boolean; keys: { id: string; name: string; ending: string; createdAt: string; lastUsedAt: string | null }[] };
export type Look = {
  url: string; status: number | null; error: string | null; nameMs: number | null; connectMs: number | null; secureMs: number | null; waitMs: number | null; loadMs: number | null; totalMs: number;
  bytes: number | null; redirectsTo: string | null; certificateExpiresAt: string | null;
};
export type Me = { id: string; name: string; email: string | null; teamName: string; role: Role; isDemo: boolean; emailConfirmed: boolean; emailAlerts: boolean; webhookUrl: string | null; canSendEmail: boolean; mostMonitors: number };
