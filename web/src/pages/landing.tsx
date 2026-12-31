import { useMutation, useQueryClient } from "@tanstack/react-query";
import { BadgeCheck, CircleAlert, CircleCheck, FlaskConical, Gauge, HeartPulse, Moon, Rocket, Users } from "lucide-react";
import { useEffect, useState } from "react";
import { Link, useNavigate } from "react-router";
import { LookBox } from "../components/look";
import { Button, buttonClass, Choice, Footer, Logo, Problem, StateMark } from "../components/ui";
import { UptimeBars } from "../components/uptime-bars";
import cape from "../images/cape.webp";
import lifeboat from "../images/lifeboat.webp";
import lighthouse from "../images/lighthouse.webp";
import servers from "../images/servers.webp";
import { api, useMe } from "../lib/api";
import { ms } from "../lib/format";
import type { Me } from "../lib/types";

type Bar = { service: string; name: string; depth: number; from: number; time: number; color: string; error?: string };
const broken: Bar[] = [
  { service: "storefront", name: "POST /checkout", depth: 0, from: 0, time: 3120, color: "bg-s0", error: "502" },
  { service: "orders", name: "Create the order", depth: 1, from: 24, time: 3080, color: "bg-s1", error: "payment failed" },
  { service: "stock", name: "Reserve 2 items", depth: 2, from: 38, time: 31, color: "bg-s2" },
  { service: "payments", name: "Charge the card", depth: 2, from: 76, time: 3012, color: "bg-s3", error: "no answer from the bank after 3 s" },
];
const fine: Bar[] = [
  { service: "storefront", name: "POST /checkout", depth: 0, from: 0, time: 412, color: "bg-s0" },
  { service: "orders", name: "Create the order", depth: 1, from: 22, time: 377, color: "bg-s1" },
  { service: "stock", name: "Reserve 2 items", depth: 2, from: 36, time: 29, color: "bg-s2" },
  { service: "payments", name: "Charge the card", depth: 2, from: 72, time: 306, color: "bg-s3" },
];

function Checkout() {
  const [state, setState] = useState<"broken" | "fine">("broken");
  const bars = state === "broken" ? broken : fine, whole = bars[0]!.time;
  return (
    <div className="night rounded-2xl p-5 sm:p-7">
      <div className="flex flex-wrap items-center justify-between gap-3"><p className="text-sm text-muted">One request, four services</p><Choice label="The bank" value={state} options={[["broken", "Bank is slow"], ["fine", "Bank is fine"]]} onChange={setState} /></div>
      <ul key={state} className="mt-6 space-y-3">{bars.map((bar, index) => { const isOrigin = bar.error && index === bars.length - 1; return (
        <li key={bar.service} className={`rounded-lg px-3 py-2.5 ${isOrigin ? "bg-down-soft" : ""}`}>
          <div className="flex items-baseline justify-between gap-3 text-sm" style={{ paddingLeft: bar.depth * 14 }}><p className="min-w-0"><strong>{bar.service}</strong> <span className="text-muted">{bar.name}</span></p><span className="shrink-0 font-semibold tabular-nums">{ms(bar.time)}</span></div>
          <span className="relative mt-2 block h-3 rounded-full bg-sunk" aria-hidden><span className={`grow absolute inset-y-0 min-w-1 rounded-full ${bar.color}`} style={{ left: `${(bar.from / whole) * 100}%`, width: `${(bar.time / whole) * 100}%`, animationDelay: `${index * 0.18}s` }} /></span>
          {bar.error && <p className={`mt-2 flex items-center gap-1.5 text-sm ${isOrigin ? "font-bold text-down" : "text-muted"}`} style={{ paddingLeft: bar.depth * 14 }}><CircleAlert size={15} className="shrink-0" aria-hidden />{bar.error}{isOrigin ? ". It begins here." : ", passed on"}</p>}
        </li>); })}</ul>
      <p role="status" className="mt-5 flex items-center gap-2.5 border-t border-line pt-4 font-semibold">{state === "broken" ? <><CircleAlert size={20} className="shrink-0 text-down" aria-hidden />The shop shows an error. The cause is two services away.</> : <><CircleCheck size={20} className="shrink-0 text-up" aria-hidden />The order went through.</>}</p>
      <p className="mt-2 text-xs text-muted">Example with made-up times</p>
    </div>
  );
}

const night = [
  { at: "03:12", title: "The bank gets slow", text: "Payments wait three seconds and give up. Checkouts begin to fail." },
  { at: "03:13", title: "One incident, not four", text: "Three services report errors. TracePulse follows the failed requests and opens one incident, at payments." },
  { at: "03:14", title: "Somebody takes it", text: "The alert is in your chat. One click tells the others that it is taken care of." },
  { at: "03:41", title: "It closes itself", text: "Requests go through again. The history stays, with every note and every step." },
];

const more = [
  { icon: Gauge, title: "Goals with a budget", text: "Say that 99.5% of payments should work. You see how much may still go wrong, and how fast it is being used up." },
  { icon: FlaskConical, title: "API tests from your OpenAPI file", text: "Import the description and get the first requests with their checks. Values from one answer go into the next request." },
  { icon: HeartPulse, title: "Jobs that report by themselves", text: "Your backup calls one address when it is done. When the call does not come, you hear about it." },
  { icon: BadgeCheck, title: "Certificates and DNS", text: "A warning days before a certificate ends, and right away when a name leads to the wrong place." },
  { icon: Rocket, title: "New versions on the chart", text: "A line marks each release, so you see if it began right after one." },
  { icon: Users, title: "A team with roles", text: "Some look, some take care of incidents, and owners manage keys and people. Every change is written down." },
];

// Counted from the day of the visit, so the example always ends today.
const exampleDays = Array.from({ length: 90 }, (_, index) => ({ day: new Date(Date.now() - (89 - index) * 86_400_000).toISOString().slice(0, 10), checks: 288, failed: { 23: 6, 61: 21 }[index] ?? 0 }));

const settings = `OTEL_SERVICE_NAME=payments
OTEL_EXPORTER_OTLP_ENDPOINT=${window.location.origin}
OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf
OTEL_EXPORTER_OTLP_HEADERS=x-tracepulse-key=…`;

const photo = "absolute top-0 right-[-34%] aspect-[1024/683] h-[30rem] max-w-none sm:right-0 sm:h-[54rem]";

export function Landing() {
  const me = useMe();
  const client = useQueryClient();
  const navigate = useNavigate();
  useEffect(() => { document.title = "TracePulse, find the service that broke"; }, []);
  const demo = useMutation({ mutationFn: () => api<Me>("/auth/demo", "POST"), onSuccess: (account) => { client.clear(); client.setQueryData(["me"], account); void navigate("/overview"); } });
  const start = me.data ? <Link to="/overview" className={`${buttonClass()} min-h-12 px-6 text-base`}>Open TracePulse</Link> : <><Button busy={demo.isPending} onClick={() => demo.mutate()} className="min-h-12 px-6 text-base">Open the demo</Button><Link to="/register" className={`${buttonClass("plain")} min-h-12 px-6 text-base`}>Create an account</Link></>;
  return (
    <>
      <div className="night relative isolate overflow-hidden">
        {/* The photo keeps its shape and size, so the light always stands on the lantern. */}
        <img src={lighthouse} alt="" className={`${photo} -z-20 mask-linear-180 mask-linear-from-70% mask-linear-to-100%`} />
        <div aria-hidden className="absolute inset-x-0 top-0 -z-10 h-[30rem] bg-linear-to-b from-night/20 via-night/70 via-55% to-night sm:hidden" /><div aria-hidden className="absolute inset-0 -z-10 hidden bg-linear-to-r from-night from-25% via-night/55 via-60% to-transparent sm:block" />
        <div aria-hidden className={`${photo} -z-10`}><span className="lamp" style={{ left: "65.9%", top: "28.5%" }} /><span className="beam" style={{ left: "65.9%", top: "28.5%" }} /></div>
        <header className="mx-auto flex max-w-6xl items-center justify-between px-5 py-5"><Logo />{!me.data && <Link to="/login" className={buttonClass("plain")}>Sign in</Link>}</header>
        <div className="mx-auto max-w-6xl px-5 pt-40 pb-20 sm:pt-24 sm:pb-32">
          <h1 className="rise max-w-2xl text-[2.6rem] leading-[1.04] font-extrabold tracking-[-0.025em] sm:text-6xl">Something broke. See <span className="text-accent">which service</span> it was.</h1>
          <p className="rise mt-6 max-w-lg text-lg text-ink/85" style={{ animationDelay: "0.1s" }}>TracePulse watches your websites and follows each request through your services. When one fails, it shows you the step where it began.</p>
          <div className="rise mt-8 flex flex-wrap gap-3" style={{ animationDelay: "0.2s" }}>{start}</div>
          {!me.data && <p className="mt-3 text-sm text-ink/75">The demo needs no email.</p>}
          <div className="mt-4 max-w-md"><Problem error={demo.error} /></div>
          <div className="rise mt-12" style={{ animationDelay: "0.3s" }}><p className="mb-3 font-semibold">Or look at your own site first</p><LookBox /></div>
        </div>
      </div>

      <main>
        <section aria-labelledby="checkout" className="mx-auto grid grid-cols-1 max-w-6xl items-center gap-12 px-5 py-24 lg:grid-cols-[minmax(0,1fr)_minmax(0,1.15fr)]">
          <div className="reveal"><h2 id="checkout" className="text-4xl font-extrabold tracking-tight">The shop fails, but the shop is not the problem</h2><p className="mt-4 text-lg text-muted">A customer presses "Pay" and sees an error. Behind that button are four services, and three of them now write errors into their logs.</p><p className="mt-4 text-lg text-muted">A trace is the way of this one request. TracePulse reads it from the end: the first failed step with no failed step below it is where to look.</p></div>
          <div className="reveal"><Checkout /></div>
        </section>

        <section aria-labelledby="night" className="night"><div className="mx-auto grid grid-cols-1 max-w-6xl gap-12 px-5 py-24 lg:grid-cols-2">
          <img src={lifeboat} alt="" loading="lazy" className="reveal h-72 w-full rounded-2xl object-cover lg:h-full lg:max-h-[34rem]" />
          <div><h2 id="night" className="text-4xl font-extrabold tracking-tight">One night in production</h2>
            <ol className="mt-8">{night.map((step, index) => <li key={step.at} className="reveal relative grid grid-cols-[4rem_minmax(0,1fr)] gap-5 pb-8 last:pb-0">{index < night.length - 1 && <span aria-hidden className="absolute top-8 bottom-1 left-8 w-px bg-line" />}<span className={`text-xl font-bold tabular-nums ${index === 0 ? "text-down" : index === 3 ? "text-up" : "text-accent"}`}>{step.at}</span><div><h3 className="text-lg font-bold">{step.title}</h3><p className="mt-1 text-muted">{step.text}</p></div></li>)}</ol>
          </div>
        </div></section>

        <section aria-labelledby="connect" className="mx-auto grid grid-cols-1 max-w-6xl items-center gap-12 px-5 py-24 lg:grid-cols-[minmax(0,1.15fr)_minmax(0,1fr)]">
          <div className="reveal relative"><img src={servers} alt="" loading="lazy" className="aspect-[4/3] w-full rounded-2xl object-cover" /><pre tabIndex={0} aria-label="Settings for OpenTelemetry" className="night relative mx-4 -mt-16 overflow-x-auto rounded-xl border border-line p-5 font-mono text-[13px] leading-relaxed sm:mx-8">{settings}</pre></div>
          <div className="reveal"><h2 id="connect" className="text-4xl font-extrabold tracking-tight">Four settings, and your code stays yours</h2><p className="mt-4 text-lg text-muted">TracePulse takes traces and logs with OpenTelemetry, the open standard. It works with Java, .NET, Node.js, Python and more, and you can leave at any time by changing one address.</p><p className="mt-4 text-lg text-muted">Passwords, tokens and cookies are taken out before anything is saved.</p></div>
        </section>

        <section aria-labelledby="more" className="border-y border-line bg-panel"><div className="mx-auto max-w-6xl px-5 py-24">
          <h2 id="more" className="max-w-xl text-4xl font-extrabold tracking-tight">It also looks from the outside</h2>
          <ul className="mt-12 grid grid-cols-1 gap-x-12 gap-y-10 sm:grid-cols-2 lg:grid-cols-3">{more.map(({ icon: Icon, title, text }) => <li key={title} className="reveal"><Icon size={26} className="text-accent" aria-hidden /><h3 className="mt-3 text-lg font-bold">{title}</h3><p className="mt-1.5 text-muted">{text}</p></li>)}</ul>
        </div></section>

        <section aria-labelledby="status" className="mx-auto grid grid-cols-1 max-w-6xl items-center gap-12 px-5 py-24 lg:grid-cols-[minmax(0,1fr)_minmax(0,1.15fr)]">
          <div className="reveal"><h2 id="status" className="text-4xl font-extrabold tracking-tight">Tell your customers before they ask</h2><p className="mt-4 text-lg text-muted">Share one page with the state of your services and the work you planned. It shows no addresses and no technical details. A small badge brings the state into your README.</p></div>
          <div className="reveal overflow-hidden rounded-2xl border border-line bg-panel"><img src={cape} alt="" loading="lazy" className="h-44 w-full object-cover object-[50%_35%]" /><div className="p-6"><div className="mb-4 flex items-center justify-between"><p className="font-bold">Checkout</p><StateMark state="Up" /></div><UptimeBars days={exampleDays} tall /><p className="mt-4 text-xs text-muted">Example with made-up numbers. Each bar is a day, and a red foot means that checks failed.</p></div></div>
        </section>

        <section className="night relative isolate overflow-hidden"><div aria-hidden className="absolute inset-0 -z-10 opacity-60"><span className="beam" style={{ left: "104%", top: "20%" }} /></div><div className="mx-auto flex max-w-6xl flex-wrap items-center justify-between gap-8 px-5 py-20"><div className="max-w-xl"><Moon size={28} className="text-accent" aria-hidden /><h2 className="mt-3 text-4xl font-extrabold tracking-tight">Break the example shop</h2><p className="mt-3 text-lg text-muted">In the demo you can let the bank get slow and watch how TracePulse finds it. Everything in it is deleted after a day.</p></div><div className="flex flex-wrap gap-3">{start}</div></div></section>
      </main>
      <Footer />
    </>
  );
}
