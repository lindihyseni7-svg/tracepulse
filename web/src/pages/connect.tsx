import { useMutation, useQueryClient } from "@tanstack/react-query";
import { CircleCheck, KeyRound, LoaderCircle, Trash2 } from "lucide-react";
import { useState } from "react";
import { Link } from "react-router";
import servers from "../images/servers.webp";
import { Button, buttonClass, Copy, Field, Loading, PageHead, Panel, Problem } from "../components/ui";
import { api, useLive, useMe } from "../lib/api";
import { ago, count } from "../lib/format";
import type { IntakeState } from "../lib/types";

const languages = ["Node.js", "Python", "Java", ".NET", "Try it with curl"] as const;
type Language = (typeof languages)[number];

export function snippet(language: Language, home: string, key: string) {
  const settings = [`OTEL_SERVICE_NAME=my-service`, `OTEL_EXPORTER_OTLP_ENDPOINT=${home}`, `OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf`, `OTEL_EXPORTER_OTLP_HEADERS=x-tracepulse-key=${key}`, `OTEL_METRICS_EXPORTER=none`];
  const lines = settings.map((line) => `export ${line}`).join("\n");
  switch (language) {
    case "Node.js": return `npm install @opentelemetry/api @opentelemetry/auto-instrumentations-node\n\n${lines}\nnode --require @opentelemetry/auto-instrumentations-node/register app.js`;
    case "Python": return `pip install opentelemetry-distro opentelemetry-exporter-otlp-proto-http\nopentelemetry-bootstrap -a install\n\n${lines}\nopentelemetry-instrument python app.py`;
    case "Java": return `curl -LO https://github.com/open-telemetry/opentelemetry-java-instrumentation/releases/latest/download/opentelemetry-javaagent.jar\n\n${lines}\njava -javaagent:opentelemetry-javaagent.jar -jar app.jar`;
    case ".NET": return `dotnet add package OpenTelemetry.Extensions.Hosting\ndotnet add package OpenTelemetry.Instrumentation.AspNetCore\ndotnet add package OpenTelemetry.Instrumentation.Http\ndotnet add package OpenTelemetry.Exporter.OpenTelemetryProtocol\n\n# In Program.cs:\n#   builder.Services.AddOpenTelemetry()\n#       .WithTracing(x => x.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation())\n#       .UseOtlpExporter();\n\n${lines}\ndotnet run`;
    default: return `NOW=$(date +%s)\ncurl ${home}/v1/traces \\\n  -H "x-tracepulse-key: ${key}" -H "content-type: application/json" \\\n  -d '{"resourceSpans":[{"resource":{"attributes":[{"key":"service.name","value":{"stringValue":"my-service"}}]},\n    "scopeSpans":[{"spans":[{"traceId":"'$(openssl rand -hex 16)'","spanId":"'$(openssl rand -hex 8)'","name":"GET /hello","kind":2,\n      "startTimeUnixNano":"'$NOW'000000000","endTimeUnixNano":"'$NOW'120000000"}]}]}]}'`;
  }
}

export function Connect() {
  const client = useQueryClient();
  const isOwner = useMe().data?.role === "Owner";
  const state = useLive<IntakeState>("/intake");
  const [language, setLanguage] = useState<Language>("Node.js");
  const [key, setKey] = useState<string | null>(null);
  const make = useMutation({ mutationFn: (name: string) => api<{ key: string }>("/intake/keys", "POST", { name }), onSuccess: async (made) => { setKey(made.key); await client.invalidateQueries({ queryKey: ["/intake"] }); } });
  const remove = useMutation({ mutationFn: (id: string) => api(`/intake/keys/${id}`, "DELETE"), onSuccess: () => client.invalidateQueries({ queryKey: ["/intake"] }) });
  if (!state.data) return state.error ? <Problem error={state.error} /> : <Loading />;
  const { today, mostPerDay, hasTraces, keys } = state.data;
  const used = keys.some((item) => item.lastUsedAt);
  const text = snippet(language, window.location.origin, key ?? "YOUR_KEY");
  return (
    <>
      <PageHead title="Connect a service">TracePulse speaks OpenTelemetry. Your program sends its traces and logs here directly, and no other server is needed.</PageHead>
      <div className="grid grid-cols-1 items-start gap-6 xl:grid-cols-[minmax(0,1.7fr)_minmax(0,1fr)]">
        <div className="space-y-6">
          <Panel title="1. Make a key" note="A program needs it to send something. It can't read anything with it."><div className="space-y-4 p-5">
            {key ? <div className="rise rounded-xl bg-sunk p-4"><p className="font-semibold">Here is your key. It is shown only now, so copy it.</p><div className="mt-2 flex flex-wrap items-center gap-3"><code className="font-mono text-sm break-all">{key}</code><Copy text={key} /></div></div>
              : isOwner ? <form className="flex flex-wrap items-end gap-3" onSubmit={(event) => { event.preventDefault(); make.mutate(String(new FormData(event.currentTarget).get("name"))); }}><div className="min-w-52 flex-1"><Field label="Name of the key">{(props) => <input {...props} name="name" required maxLength={80} placeholder="my-service on Render" />}</Field></div><Button type="submit" busy={make.isPending}><KeyRound size={16} aria-hidden />Make key</Button></form> : <p className="text-muted">Only an owner of the team can make a key.</p>}
            <Problem error={make.error ?? remove.error} />
            {keys.length > 0 && <ul className="divide-y divide-line border-t border-line">{keys.map((item) => <li key={item.id} className="flex items-center gap-3 py-2.5 text-sm"><span className="min-w-0 truncate font-semibold">{item.name}</span><span className="font-mono text-xs text-muted">…{item.ending}</span><span className="ml-auto text-muted">{item.lastUsedAt ? `used ${ago(item.lastUsedAt)}` : "not used yet"}</span>{isOwner && <button type="button" aria-label={`Delete the key ${item.name}`} disabled={remove.isPending} onClick={() => remove.mutate(item.id)} className="grid size-9 place-items-center rounded-lg text-muted hover:bg-sunk"><Trash2 size={16} aria-hidden /></button>}</li>)}</ul>}
          </div></Panel>
          <Panel title="2. Start your program with these settings"><div className="p-5">
            <div role="group" aria-label="Language" className="flex flex-wrap gap-1.5">{languages.map((name) => <button key={name} type="button" aria-pressed={language === name} onClick={() => setLanguage(name)} className={`min-h-9 rounded-lg px-3 text-sm font-semibold ${language === name ? "bg-accent text-on-accent" : "bg-sunk text-muted hover:text-ink"}`}>{name}</button>)}</div>
            <div className="night relative mt-4 rounded-xl"><div className="absolute top-1.5 right-1.5 rounded-md bg-panel"><Copy text={text} /></div><pre className="overflow-x-auto p-4 pt-11 font-mono text-[13px] leading-relaxed" tabIndex={0} aria-label={`Settings for ${language}`}>{text}</pre></div>
          </div></Panel>
          <Panel title="3. Wait for the first trace"><div role="status" className="flex flex-wrap items-center gap-3 p-5">{used ? <><CircleCheck size={22} className="text-up" aria-hidden /><p className="font-semibold">Traces are arriving.</p><Link to="/services" className={buttonClass()}>See the services</Link></> : <><LoaderCircle size={20} className="animate-spin text-muted" aria-hidden /><p className="text-muted">{keys.length === 0 ? "This page looks by itself as soon as there is a key." : "Nothing has come in with your key yet. This page looks again every few seconds."}</p>{hasTraces && <Link to="/services" className="font-semibold text-accent underline underline-offset-4">See the services</Link>}</>}</div></Panel>
        </div>
        <div className="space-y-6">
          <img src={servers} alt="" width={1024} height={683} className="aspect-[3/2] w-full rounded-xl object-cover" />
          <Panel title="Today"><div className="p-5"><p className="text-2xl font-bold tabular-nums">{count(today)}<span className="text-sm font-normal text-muted"> of {count(mostPerDay)} spans and logs</span></p><span aria-hidden className="mt-3 block h-2 overflow-hidden rounded-full bg-sunk"><span className="grow block h-full rounded-full bg-p95" style={{ width: `${Math.min(100, (today / mostPerDay) * 100)}%` }} /></span><p className="mt-3 text-sm text-muted">What comes after that is refused until midnight UTC. A busy program should send only a part of its traces, for example with <code className="font-mono text-xs">OTEL_TRACES_SAMPLER=parentbased_traceidratio</code>.</p></div></Panel>
          <Panel title="What is kept"><ul className="list-disc space-y-1.5 p-5 pl-9 text-sm text-muted"><li>Single traces and logs for 3 days, hourly sums for 90 days</li><li>No passwords, tokens or cookies: values with such names are replaced before they are saved</li><li>No text after the question mark of an address</li></ul></Panel>
        </div>
      </div>
    </>
  );
}
