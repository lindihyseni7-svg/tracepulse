import { useMutation, useQueryClient } from "@tanstack/react-query";
import { BellRing, Gauge, Megaphone, ShieldCheck } from "lucide-react";
import { useEffect } from "react";
import { Link, useNavigate } from "react-router";
import { UptimeBars } from "../components/uptime-bars";
import { Button, buttonClass, Footer, Logo, Problem, StateMark } from "../components/ui";
import { api, useMe } from "../lib/api";
import type { Me } from "../lib/types";

const story = [
  { at: "03:12:00", title: "A check gets no answer", text: "TracePulse calls your address on a new connection, like a visitor would." },
  { at: "03:12:30", title: "It looks a second time", text: "One failed check can be a coincidence. Only the second one in a row counts." },
  { at: "03:12:33", title: "You get the alert", text: "In Discord, Slack, your own webhook or by email, with the reason in plain words." },
  { at: "03:41:00", title: "It works again", text: "The incident closes itself, and you see how long it lasted." },
];

const parts = [
  { icon: Gauge, title: "How fast, not only if", text: "Average and 95th percentile for a day, a week or a month. You see an API get slow before it stops." },
  { icon: BellRing, title: "Alerts that arrive", text: "Each alert is saved together with its incident and tried again if your chat is down too." },
  { icon: Megaphone, title: "A page for your customers", text: "Choose the monitors and share one link. It shows the state of each service, but no addresses or technical details." },
  { icon: ShieldCheck, title: "Checks what matters", text: "An expected status, a word that has to be in the answer, and the day when the certificate ends." },
];

/** A heartbeat of a server, with the moment it stops. The words under it tell the same. */
function Trace() {
  return (
    <figure className="relative">
      <svg viewBox="0 0 1200 220" className="w-full" aria-hidden preserveAspectRatio="xMidYMid slice" style={{ minHeight: "9rem" }}>
        <path d="M0 200H1200" stroke="#ffffff1c" /><path d="M0 110H1200" stroke="#ffffff10" /><path d="M0 20H1200" stroke="#ffffff10" />
        <rect x="560" y="0" width="330" height="220" fill="#ff7d6814" />
        <path className="trace" pathLength={1} fill="none" stroke="#3fdc9d" strokeWidth={3} strokeLinejoin="round" strokeLinecap="round"
          d="M0 150 L70 146 L95 90 L118 176 L140 142 L215 148 L240 84 L264 178 L286 144 L360 147 L384 96 L408 172 L430 145 L505 149 L528 88 L550 182 L560 200 L890 200 L902 200 L926 60 L950 170 L972 146 L1046 148 L1070 92 L1094 176 L1116 144 L1200 147" />
        <circle className="note" style={{ animationDelay: "1.7s" }} cx="560" cy="200" r="7" fill="#ff7d68" /><circle className="note" style={{ animationDelay: "2.5s" }} cx="890" cy="200" r="7" fill="#3fdc9d" />
      </svg>
      <figcaption className="sr-only">A line that shows the answers of a server. At 03:12 it goes flat, and at 03:41 it starts again.</figcaption>
    </figure>
  );
}

const exampleDays = Array.from({ length: 90 }, (_, index) => {
  const day = new Date(Date.now() - (89 - index) * 86_400_000).toISOString().slice(0, 10);
  return { day, checks: 288, failed: { 23: 6, 61: 21 }[index] ?? 0 };
});

export function Landing() {
  const me = useMe();
  const client = useQueryClient();
  const navigate = useNavigate();
  useEffect(() => { document.title = "TracePulse, uptime and response times for websites and APIs"; }, []);
  const demo = useMutation({ mutationFn: () => api<Me>("/auth/demo", "POST"), onSuccess: (account) => { client.clear(); client.setQueryData(["me"], account); void navigate("/monitors"); } });
  const start = me.data ? <Link to="/monitors" className={buttonClass()}>Open my monitors</Link> : <><Button busy={demo.isPending} onClick={() => demo.mutate()}>Try the demo</Button><Link to="/register" className={buttonClass("plain")}>Create an account</Link></>;
  return (
    <>
      <div className="night overflow-hidden">
        <header className="mx-auto flex max-w-6xl items-center justify-between px-5 py-5"><Logo />{!me.data && <Link to="/login" className={buttonClass("quiet")}>Sign in</Link>}</header>
        <div className="mx-auto max-w-6xl px-5 pt-14 pb-10 sm:pt-20">
          <h1 className="max-w-4xl text-5xl leading-[1.02] font-extrabold tracking-[-0.035em] sm:text-7xl">Your API stopped at 03:12. <span className="text-accent">You knew at 03:13.</span></h1>
          <p className="mt-6 max-w-xl text-lg text-muted">TracePulse calls your websites and APIs up to once a minute, measures how fast they answer, and tells you when one goes down.</p>
          <div className="mt-8 flex flex-wrap gap-3">{start}</div>
          {!me.data && <p className="mt-3 text-sm text-muted">The demo needs no email and disappears after a day.</p>}
          <div className="mt-4 max-w-md"><Problem error={demo.error} /></div>
        </div>
        <Trace />
      </div>

      <main>
        <section aria-labelledby="story" className="mx-auto max-w-6xl px-5 py-20">
          <h2 id="story" className="text-3xl font-bold tracking-tight">What happens in that minute</h2>
          <ol className="mt-10 grid gap-x-8 gap-y-10 sm:grid-cols-2 lg:grid-cols-4">
            {story.map((step, index) => <li key={step.at} className={`border-t-2 pt-4 ${index === 0 || index === 1 ? "border-down" : index === 2 ? "border-late" : "border-up"}`}><p className="font-mono text-sm text-muted">{step.at}</p><h3 className="mt-2 text-lg font-bold">{step.title}</h3><p className="mt-1 text-muted">{step.text}</p></li>)}
          </ol>
        </section>

        <section aria-labelledby="days" className="border-y border-line bg-panel"><div className="mx-auto grid max-w-6xl items-center gap-12 px-5 py-20 lg:grid-cols-2">
          <div><h2 id="days" className="text-3xl font-bold tracking-tight">90 days at one look</h2><p className="mt-3 max-w-md text-muted">Each bar is a day. A short bar with a red foot had failures, and a tiny one had no checks. Point at a bar to read it.</p></div>
          <div className="rounded-2xl border border-line bg-page p-6"><div className="mb-4 flex items-center justify-between"><p className="font-bold">Checkout API</p><StateMark state="Up" /></div><UptimeBars days={exampleDays} tall /><p className="mt-4 text-xs text-muted">Example with made-up numbers</p></div>
        </div></section>

        <section aria-label="What it does" className="mx-auto grid max-w-6xl gap-x-12 gap-y-12 px-5 py-20 sm:grid-cols-2">
          {parts.map(({ icon: Icon, title, text }) => <div key={title} className="flex gap-4"><Icon size={26} className="mt-0.5 shrink-0 text-accent" aria-hidden /><div><h2 className="text-lg font-bold">{title}</h2><p className="mt-1 text-muted">{text}</p></div></div>)}
        </section>

        <section className="mx-auto max-w-6xl px-5 pb-20"><div className="night flex flex-wrap items-center justify-between gap-6 rounded-3xl px-8 py-10"><div><h2 className="text-2xl font-bold">See it with example data</h2><p className="mt-1 text-muted">Three monitors, one open incident and a status page are waiting in the demo.</p></div><div className="flex flex-wrap gap-3">{start}</div></div></section>
      </main>
      <Footer />
    </>
  );
}
