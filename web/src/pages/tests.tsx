import { useMutation, useQueryClient } from "@tanstack/react-query";
import { ArrowDown, ArrowLeft, ArrowUp, CircleAlert, CircleCheck, FileUp, FlaskConical, Pencil, Play, Plus, Trash2 } from "lucide-react";
import { useState, type ReactNode } from "react";
import { Link, useNavigate, useParams } from "react-router";
import { Button, buttonClass, Choice, Confirm, Dialog, Empty, Field, inputClass, Loading, PageHead, Panel, Problem } from "../components/ui";
import { ApiError, api, fieldsOf, useLive, useMe } from "../lib/api";
import { ago, ms, plural, showTime } from "../lib/format";
import type { ApiStep, Collection, CollectionRow, CollectionSettings, Environment, Expect, Run, StepResult } from "../lib/types";

const newStep = (): ApiStep => ({ name: "New request", method: "GET", path: "/", headers: [], body: null, expect: [{ what: "status", path: null, how: "is", value: "200" }], keep: [] });
const methods = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD"];
const small = "min-h-9 min-w-0 rounded-md border border-line bg-panel px-2.5 text-sm placeholder:text-muted";
const icon = "grid size-9 shrink-0 place-items-center rounded-lg text-muted hover:bg-sunk hover:text-ink disabled:opacity-30";

export const Method = ({ name }: { name: string }) => <span className="w-14 shrink-0 font-mono text-xs font-bold text-muted">{name}</span>;

type Imported = CollectionSettings & { leftOut: number };

function Import({ onClose }: { onClose: () => void }) {
  const client = useQueryClient();
  const navigate = useNavigate();
  const [way, setWay] = useState<"link" | "text">("link");
  const [text, setText] = useState("");
  const read = useMutation({
    mutationFn: async (values: { url?: string; text?: string }) => {
      if (values.text === undefined) return api<Imported>("/collections/import", "POST", values);
      let json = values.text;
      if (!json.trim().startsWith("{")) {
        const { parse } = await import("yaml");
        try { json = JSON.stringify(parse(json)); } catch { throw new ApiError(400, "Please check the marked fields.", { text: "This is neither JSON nor YAML." }); }
      }
      return api<Imported>("/collections/import", "POST", { text: json });
    },
  });
  const save = useMutation({ mutationFn: ({ name, environments, steps }: Imported) => api<{ id: string }>("/collections", "POST", { name, environments, steps }), onSuccess: async (made) => { await client.invalidateQueries(); void navigate(`/tests/${made.id}`); } });
  const wrong = fieldsOf(read.error);
  const found = read.data;
  return (
    <Dialog title="Tests from an OpenAPI description" onClose={onClose} wide>
      {found ? <div className="space-y-5">
        <p>TracePulse made <strong>{plural(found.steps.length, "request")}</strong> for {found.name}, sent to <span className="font-mono text-sm break-all">{found.environments[0]?.baseUrl}</span>.{found.leftOut > 0 && ` ${found.leftOut} more did not fit.`} Nothing is saved or sent yet.</p>
        <ul className="max-h-72 divide-y divide-line overflow-y-auto rounded-lg border border-line" tabIndex={0} aria-label="Requests">{found.steps.map((step, index) => <li key={index} className="flex gap-3 px-4 py-2.5 text-sm"><Method name={step.method} /><span className="min-w-0"><span className="font-semibold">{step.name}</span><span className="block truncate font-mono text-xs text-muted">{step.path}</span></span></li>)}</ul>
        {found.steps.some((step) => step.method !== "GET" && step.method !== "HEAD") && <p className="rounded-lg bg-late-soft px-4 py-3 text-sm text-late">Some of these requests change data. Remove them, or use an environment that is made for tests.</p>}
        <Problem error={save.error} /><div className="flex justify-end gap-2"><Button look="plain" onClick={() => read.reset()}>Back</Button><Button busy={save.isPending} onClick={() => save.mutate(found)}>Save these tests</Button></div>
      </div> : <form className="space-y-5" onSubmit={(event) => { event.preventDefault(); read.mutate(way === "link" ? { url: String(new FormData(event.currentTarget).get("url")) } : { text }); }}>
        <Choice label="Where it is" value={way} options={[["link", "From a link"], ["text", "File or text"]]} onChange={(next) => { setWay(next); read.reset(); }} />
        {way === "link" ? <Field label="Address of the description" hint="A public address of a JSON file. Choose a file for YAML." error={wrong.url}>{(props) => <input {...props} name="url" type="url" required placeholder="https://api.example.com/openapi.json" />}</Field> : <>
          <label className={`${buttonClass("plain")} cursor-pointer focus-within:outline-2 focus-within:outline-accent`}><FileUp size={16} aria-hidden />Choose a file<input type="file" accept=".json,.yaml,.yml" className="sr-only" onChange={(event) => { const file = event.target.files?.[0]; if (file) void file.text().then(setText); }} /></label>
          <Field label="JSON or YAML" error={wrong.text}>{(props) => <textarea {...props} required rows={9} value={text} onChange={(event) => setText(event.target.value)} className={`${inputClass} font-mono text-xs`} placeholder={"openapi: 3.0.0\npaths:\n  /health:\n    get: …"} />}</Field></>}
        <Problem error={read.error} /><div className="flex justify-end gap-2"><Button look="plain" onClick={onClose}>Cancel</Button><Button type="submit" busy={read.isPending}>Read it</Button></div>
      </form>}
    </Dialog>
  );
}

export function Tests() {
  const client = useQueryClient();
  const navigate = useNavigate();
  const canChange = useMe().data?.role !== "Viewer";
  const list = useLive<CollectionRow[]>("/collections");
  const [importing, setImporting] = useState(false);
  const make = useMutation({ mutationFn: () => api<{ id: string }>("/collections", "POST", { name: "New API tests", environments: [{ name: "Production", baseUrl: "https://api.example.com", variables: [] }], steps: [{ ...newStep(), name: "Health check", path: "/health" }] }), onSuccess: async (made) => { await client.invalidateQueries(); void navigate(`/tests/${made.id}/edit`); } });
  const add = canChange && <><Button look="plain" busy={make.isPending} onClick={() => make.mutate()}><Plus size={17} aria-hidden />By hand</Button><Button onClick={() => setImporting(true)}><FileUp size={17} aria-hidden />From OpenAPI</Button></>;
  return (
    <>
      <PageHead title="API tests" action={list.data && list.data.length > 0 && add}>Requests that run one after the other and check each answer. A monitor can run them for you.</PageHead>
      <Problem error={make.error} />
      {list.isPending ? <Loading /> : !list.data ? <Problem error={list.error} /> : list.data.length === 0 ? <Empty title="No tests yet" action={<div className="flex justify-center gap-2">{add}</div>}>With an OpenAPI description, TracePulse writes the first tests for you.</Empty> : (
        <ul className="grid grid-cols-1 gap-4 md:grid-cols-2">{list.data.map((item) => (
          <li key={item.id} className="relative rounded-xl border border-line bg-panel p-5 hover:border-muted"><FlaskConical size={20} className="text-muted" aria-hidden /><h2 className="mt-3 text-lg font-bold"><Link to={`/tests/${item.id}`} className="after:absolute after:inset-0">{item.name}</Link></h2><p className="text-sm text-muted">{plural(item.steps, "request")}</p>
            <p className="mt-4 flex items-center gap-2 text-sm">{item.lastRun ? <><Result run={item.lastRun} /><span className="ml-auto text-muted">{ago(item.lastRun.startedAt)}</span></> : <span className="text-muted">Never run</span>}</p></li>
        ))}</ul>
      )}
      {importing && <Import onClose={() => setImporting(false)} />}
    </>
  );
}

const Result = ({ run }: { run: Run }) => run.failed ? <span className="flex items-center gap-1.5 font-semibold text-down"><CircleAlert size={17} aria-hidden />{run.failed} of {run.failed + run.passed} failed</span> : <span className="flex items-center gap-1.5 font-semibold text-up"><CircleCheck size={17} aria-hidden />All {run.passed} worked</span>;

export function TestPage() {
  const { id = "" } = useParams();
  const client = useQueryClient();
  const navigate = useNavigate();
  const canChange = useMe().data?.role !== "Viewer";
  const data = useLive<Collection>(`/collections/${id}`);
  const [environment, setEnvironment] = useState("");
  const [chosen, setChosen] = useState<string | null>(null);
  const [leaving, setLeaving] = useState(false);
  const runId = chosen ?? data.data?.runs[0]?.id;
  const shown = useLive<{ run: Run; results: StepResult[] }>(runId ? `/collections/runs/${runId}` : null);
  const run = useMutation({ mutationFn: () => api<{ run: Run; results: StepResult[] }>(`/collections/${id}/run`, "POST", { environment: environment || null }), onSuccess: async (made) => { client.setQueryData([`/collections/runs/${made.run.id}`], made); setChosen(made.run.id); await client.invalidateQueries({ queryKey: [`/collections/${id}`] }); } });
  const remove = useMutation({ mutationFn: () => api(`/collections/${id}`, "DELETE"), onSuccess: async () => { await navigate("/tests"); void client.invalidateQueries(); } });
  const back = <Link to="/tests" className="mb-3 inline-flex items-center gap-1.5 text-sm font-semibold text-muted hover:text-ink"><ArrowLeft size={16} aria-hidden />All tests</Link>;
  if (data.isPending) return <Loading />;
  if (!data.data) return <><PageHead title="API tests" above={back} /><Problem error={data.error} /></>;
  const { name, environments, steps, runs } = data.data;
  const results = runId ? shown.data : null;
  return (
    <>
      <PageHead title={name} above={back} action={canChange && <>
        {environments.length > 1 && <select aria-label="Environment" value={environment} onChange={(event) => setEnvironment(event.target.value)} className="min-h-10 rounded-lg border border-line bg-panel px-3 text-sm">{environments.map((item, index) => <option key={item.name} value={index === 0 ? "" : item.name}>{item.name}</option>)}</select>}
        <Button busy={run.isPending} onClick={() => run.mutate()}><Play size={16} aria-hidden />Run</Button>
        <Link to={`/tests/${id}/edit`} className={buttonClass("plain")}><Pencil size={16} aria-hidden />Change</Link>
        <Button look="danger" onClick={() => setLeaving(true)}><Trash2 size={16} aria-hidden />Delete</Button></>}>
        <p>{plural(steps.length, "request")} to <span className="font-mono text-sm break-all">{(environments.find((item) => item.name === environment) ?? environments[0])?.baseUrl}</span></p>
      </PageHead>
      <div className="space-y-6">
        <Problem error={run.error} />
        <div className="grid grid-cols-1 items-start gap-6 lg:grid-cols-[minmax(0,1fr)_17rem]">
          <Panel title={results ? `Run of ${showTime(results.run.startedAt)}` : "Requests"} note={results ? `${results.run.environment}, ${ms(results.run.durationMs)}` : "Run them to see the answers."} action={results && <Result run={results.run} />}>
            {results ? <ol className="divide-y divide-line pt-3">{results.results.map((item, index) => <ResultRow key={`${results.run.id}${index}`} item={item} />)}</ol>
              : <ol className="divide-y divide-line pt-3">{steps.map((step, index) => <li key={index} className="flex gap-3 px-5 py-3 text-sm"><Method name={step.method} /><span className="min-w-0"><span className="font-semibold">{step.name}</span><span className="block truncate font-mono text-xs text-muted">{step.path}</span></span><span className="ml-auto shrink-0 text-muted">{plural(step.expect.length, "check")}</span></li>)}</ol>}
          </Panel>
          <Panel title="Runs">{runs.length === 0 ? <p className="px-5 pt-1 pb-6 text-sm text-muted">Not run yet.</p> : <ul className="px-2 pt-2 pb-3">{runs.map((item) => <li key={item.id}><button type="button" aria-pressed={item.id === runId} onClick={() => setChosen(item.id)} className={`flex w-full items-center gap-2 rounded-lg px-3 py-2 text-left text-sm ${item.id === runId ? "bg-sunk" : "hover:bg-sunk/50"}`}>{item.failed ? <CircleAlert size={16} className="shrink-0 text-down" aria-label="Failed" /> : <CircleCheck size={16} className="shrink-0 text-up" aria-label="Worked" />}<span className="truncate">{showTime(item.startedAt)}</span><span className="ml-auto text-muted tabular-nums">{ms(item.durationMs)}</span></button></li>)}</ul>}</Panel>
        </div>
      </div>
      {leaving && <Confirm title={`Delete ${name}?`} text="Its runs are deleted too, and so are the monitors that run it." action="Delete tests" busy={remove.isPending} error={remove.error} onYes={() => remove.mutate()} onClose={() => setLeaving(false)} />}
    </>
  );
}

function ResultRow({ item }: { item: StepResult }) {
  return (
    <li><details open={!item.ok} className="group"><summary className="flex list-none items-center gap-3 px-5 py-3 text-sm hover:bg-sunk/50">
      {item.ok ? <CircleCheck size={18} className="shrink-0 text-up" aria-label="Worked" /> : <CircleAlert size={18} className="shrink-0 text-down" aria-label="Failed" />}<Method name={item.method} /><span className="min-w-0 truncate font-semibold">{item.name}</span><span className="ml-auto shrink-0 tabular-nums"><strong>{item.status ?? "–"}</strong><span className="ml-3 text-muted">{ms(item.ms)}</span></span></summary>
      <div className="space-y-3 px-5 pb-4 pl-[3.1rem] text-sm"><p className="font-mono text-xs break-all text-muted">{item.url}</p>{item.error && <p className="font-semibold text-down">{item.error}</p>}
        <ul className="space-y-1">{item.checks.map((check, index) => <li key={index} className={check.ok ? "" : "text-down"}>{check.ok ? "✓" : "✗"} {check.text}{!check.ok && <span>, but it was {check.found}</span>}</li>)}</ul>
        {item.body && <pre tabIndex={0} aria-label="Answer" className="max-h-64 overflow-auto rounded-lg bg-sunk p-3 font-mono text-xs break-words whitespace-pre-wrap">{item.body}</pre>}
        <TraceOf id={item.traceId} /></div>
    </details></li>
  );
}

/** Every request carries the number of a trace. When the API sends traces here, it can be opened. */
const TraceOf = ({ id }: { id: string }) => <p className="text-xs text-muted">Trace <Link to={`/traces/${id}`} className="font-mono break-all underline underline-offset-4 hover:text-ink">{id}</Link>, if this API sends its traces here</p>;

const whats: [Expect["what"], string][] = [["status", "Status"], ["time", "Time in ms"], ["json", "JSON value"], ["header", "Header"], ["text", "Text"]];
const hows: Record<Expect["how"], string> = { is: "is", contains: "contains", exists: "exists", below: "is below" };
const howsOf: Record<Expect["what"], Expect["how"][]> = { status: ["is", "below"], time: ["below"], json: ["is", "contains", "exists", "below"], header: ["is", "contains", "exists"], text: ["contains", "is"] };

export function TestEditor() {
  const { id = "" } = useParams();
  const data = useLive<Collection>(`/collections/${id}`);
  if (data.isPending) return <Loading />;
  return data.data ? <Editor collection={data.data} /> : <Problem error={data.error} />;
}

/** Changes one item of a list and leaves the others as they are. */
const put = <T,>(items: T[], index: number, next: Partial<T>) => items.map((item, at) => (at === index ? { ...item, ...next } : item));
const without = <T,>(items: T[], index: number) => items.filter((_, at) => at !== index);

function Editor({ collection }: { collection: Collection }) {
  const client = useQueryClient();
  const navigate = useNavigate();
  const [name, setName] = useState(collection.name);
  const [environments, setEnvironments] = useState<Environment[]>(collection.environments);
  const [steps, setSteps] = useState<ApiStep[]>(collection.steps);
  const [place, setPlace] = useState(0);
  const save = useMutation({ mutationFn: () => api(`/collections/${collection.id}`, "PUT", { name, environments, steps }), onSuccess: async () => { await client.invalidateQueries(); void navigate(`/tests/${collection.id}`); } });
  const wrong = Object.values(fieldsOf(save.error));
  const step = steps[place];
  const change = (next: Partial<ApiStep>) => setSteps((now) => put(now, place, next));
  const move = (by: number) => { setSteps((now) => { const next = [...now]; [next[place], next[place + by]] = [next[place + by]!, next[place]!]; return next; }); setPlace(place + by); };
  return (
    <form onSubmit={(event) => { event.preventDefault(); save.mutate(); }}>
      <PageHead title="Change the tests" action={<><Link to={`/tests/${collection.id}`} className={buttonClass("plain")}>Cancel</Link><Button type="submit" busy={save.isPending}>Save</Button></>}>{collection.name}</PageHead>
      <div className="space-y-6">
        {save.error && <div className="space-y-1"><Problem error={save.error} />{wrong.map((text) => <p key={text} className="text-sm text-down">{text}</p>)}</div>}
        <Panel><div className="p-5"><Field label="Name">{(props) => <input {...props} required maxLength={80} value={name} onChange={(event) => setName(event.target.value)} />}</Field></div></Panel>
        <Panel title="Environments" note="The first one is used by monitors. Write {{name}} in a request to use a variable." action={environments.length < 5 && <Button look="plain" onClick={() => setEnvironments((now) => [...now, { name: `Environment ${now.length + 1}`, baseUrl: "https://", variables: now[0]!.variables.map((item) => ({ ...item, value: "" })) }])}><Plus size={16} aria-hidden />Environment</Button>}>
          <ul className="divide-y divide-line pt-3">{environments.map((item, index) => { const set = (next: Partial<Environment>) => setEnvironments((now) => put(now, index, next)); return (
            <li key={index} className="space-y-3 px-5 py-4">
              <div className="grid grid-cols-1 gap-3 sm:grid-cols-[11rem_minmax(0,1fr)_auto]"><input aria-label="Name of the environment" required maxLength={40} value={item.name} onChange={(event) => set({ name: event.target.value })} className={small} /><input aria-label={`Address of ${item.name}`} type="url" required value={item.baseUrl} onChange={(event) => set({ baseUrl: event.target.value })} className={`${small} font-mono`} />{environments.length > 1 && <button type="button" aria-label={`Remove ${item.name}`} onClick={() => setEnvironments((now) => without(now, index))} className={icon}><Trash2 size={16} aria-hidden /></button>}</div>
              {item.variables.map((variable, at) => { const setVariable = (next: Partial<typeof variable>) => set({ variables: put(item.variables, at, next) }); return <div key={at} className="grid grid-cols-[minmax(0,1fr)_minmax(0,1fr)_auto_auto] items-center gap-2 sm:ml-6"><input aria-label="Name of the variable" required pattern="[A-Za-z][A-Za-z0-9_]*" title="Letters, numbers and _" value={variable.name} onChange={(event) => setVariable({ name: event.target.value })} className={`${small} font-mono`} /><input aria-label={`Value of ${variable.name}`} type={variable.isSecret ? "password" : "text"} autoComplete="off" value={variable.value ?? ""} placeholder={variable.isSecret && variable.value === null ? "saved, not shown" : ""} onChange={(event) => setVariable({ value: event.target.value })} className={`${small} font-mono`} /><label className="flex items-center gap-1.5 text-sm"><input type="checkbox" checked={variable.isSecret} onChange={(event) => setVariable({ isSecret: event.target.checked, value: variable.value ?? "" })} className="size-4 accent-accent" />Secret</label><button type="button" aria-label={`Remove ${variable.name}`} onClick={() => set({ variables: without(item.variables, at) })} className={icon}><Trash2 size={15} aria-hidden /></button></div>; })}
              <button type="button" onClick={() => set({ variables: [...item.variables, { name: `variable${item.variables.length + 1}`, value: "", isSecret: false }] })} className="text-sm font-semibold text-accent hover:underline sm:ml-6">Add a variable</button>
            </li>); })}</ul>
        </Panel>
        <div className="grid grid-cols-1 items-start gap-6 lg:grid-cols-[18rem_minmax(0,1fr)]">
          <Panel title="Requests"><ol className="px-2 pt-2">{steps.map((item, index) => <li key={index}><button type="button" aria-pressed={index === place} onClick={() => setPlace(index)} className={`flex w-full items-center rounded-lg px-3 py-2 text-left text-sm ${index === place ? "bg-sunk" : "hover:bg-sunk/50"}`}><Method name={item.method} /><span className="truncate font-semibold">{item.name}</span></button></li>)}</ol><div className="p-3"><Button look="plain" className="w-full" disabled={steps.length >= 40} onClick={() => { setSteps((now) => [...now, newStep()]); setPlace(steps.length); }}><Plus size={16} aria-hidden />Request</Button></div></Panel>
          {step && <Panel><div className="space-y-6 p-5">
            <div className="flex items-end gap-1"><div className="flex-1"><Field label="Name of the request">{(props) => <input {...props} required maxLength={120} value={step.name} onChange={(event) => change({ name: event.target.value })} />}</Field></div><button type="button" aria-label="Move up" disabled={place === 0} onClick={() => move(-1)} className={icon}><ArrowUp size={17} aria-hidden /></button><button type="button" aria-label="Move down" disabled={place === steps.length - 1} onClick={() => move(1)} className={icon}><ArrowDown size={17} aria-hidden /></button><button type="button" aria-label="Remove this request" disabled={steps.length === 1} onClick={() => { setSteps((now) => without(now, place)); setPlace(Math.max(0, place - 1)); }} className={icon}><Trash2 size={17} aria-hidden /></button></div>
            <div className="grid grid-cols-[7rem_minmax(0,1fr)] gap-3"><Field label="Method">{(props) => <select {...props} value={step.method} onChange={(event) => change({ method: event.target.value })}>{methods.map((item) => <option key={item}>{item}</option>)}</select>}</Field><Field label="Path">{(props) => <input {...props} value={step.path} onChange={(event) => change({ path: event.target.value })} className={`${inputClass} font-mono`} placeholder="/orders/{{orderId}}" />}</Field></div>
            <Rows title="Headers" add="Add a header" onAdd={() => change({ headers: [...step.headers, { name: "", value: "" }] })}>{step.headers.map((item, index) => <div key={index} className="grid grid-cols-[minmax(0,1fr)_minmax(0,1.5fr)_auto] gap-2"><input aria-label="Name of the header" required value={item.name} placeholder="Authorization" onChange={(event) => change({ headers: put(step.headers, index, { name: event.target.value }) })} className={`${small} font-mono`} /><input aria-label={`Value of ${item.name || "the header"}`} value={item.value} placeholder="Bearer {{token}}" onChange={(event) => change({ headers: put(step.headers, index, { value: event.target.value }) })} className={`${small} font-mono`} /><button type="button" aria-label="Remove this header" onClick={() => change({ headers: without(step.headers, index) })} className={icon}><Trash2 size={15} aria-hidden /></button></div>)}</Rows>
            {step.method !== "GET" && step.method !== "HEAD" && <Field label="Body">{(props) => <textarea {...props} rows={7} value={step.body ?? ""} onChange={(event) => change({ body: event.target.value || null })} className={`${inputClass} font-mono text-xs`} placeholder={'{ "name": "Ana" }'} />}</Field>}
            <Rows title="The answer is right when" add="Add a check" onAdd={() => change({ expect: [...step.expect, { what: "json", path: "", how: "exists", value: null }] })}>{step.expect.map((item, index) => { const set = (next: Partial<Expect>) => change({ expect: put(step.expect, index, next) }); return (
              <div key={index} className="flex flex-wrap gap-2"><select aria-label="What is checked" value={item.what} onChange={(event) => { const what = event.target.value as Expect["what"]; set({ what, how: howsOf[what][0]!, path: what === "json" || what === "header" ? "" : null, value: "" }); }} className={small}>{whats.map(([value, text]) => <option key={value} value={value}>{text}</option>)}</select>
                {(item.what === "json" || item.what === "header") && <input aria-label={item.what === "json" ? "Path in the JSON" : "Name of the header"} required value={item.path ?? ""} placeholder={item.what === "json" ? "items[0].id" : "content-type"} onChange={(event) => set({ path: event.target.value })} className={`${small} w-36 flex-1 font-mono`} />}
                <select aria-label="How it is compared" value={item.how} onChange={(event) => set({ how: event.target.value as Expect["how"] })} className={small}>{howsOf[item.what].map((value) => <option key={value} value={value}>{hows[value]}</option>)}</select>
                {item.how !== "exists" && <input aria-label="Expected value" required value={item.value ?? ""} onChange={(event) => set({ value: event.target.value })} className={`${small} w-24 flex-1 font-mono`} />}
                <button type="button" aria-label="Remove this check" onClick={() => change({ expect: without(step.expect, index) })} className={icon}><Trash2 size={15} aria-hidden /></button></div>); })}</Rows>
            <Rows title="Keep for the next requests" add="Keep a value" onAdd={() => change({ keep: [...step.keep, { name: "", path: "" }] })}>{step.keep.map((item, index) => <div key={index} className="grid grid-cols-[minmax(0,1fr)_minmax(0,1.5fr)_auto] gap-2"><input aria-label="Name for the value" required pattern="[A-Za-z][A-Za-z0-9_]*" title="Letters, numbers and _" value={item.name} placeholder="orderId" onChange={(event) => change({ keep: put(step.keep, index, { name: event.target.value }) })} className={`${small} font-mono`} /><input aria-label="Its path in the JSON" required value={item.path} placeholder="data.id" onChange={(event) => change({ keep: put(step.keep, index, { path: event.target.value }) })} className={`${small} font-mono`} /><button type="button" aria-label="Don't keep this value" onClick={() => change({ keep: without(step.keep, index) })} className={icon}><Trash2 size={15} aria-hidden /></button></div>)}</Rows>
          </div></Panel>}
        </div>
      </div>
    </form>
  );
}

const Rows = ({ title, add, onAdd, children }: { title: string; add: string; onAdd: () => void; children: ReactNode }) => <fieldset className="space-y-2"><legend className="mb-1.5 text-sm font-semibold">{title}</legend>{children}<button type="button" onClick={onAdd} className="text-sm font-semibold text-accent hover:underline">{add}</button></fieldset>;
