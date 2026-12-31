import { useQueryClient } from "@tanstack/react-query";
import { Activity, Compass, FlaskConical, LogOut, Megaphone, Menu, Radar, ScrollText, Search, Settings, SunMoon, Target, TriangleAlert, Users, Waypoints, Wrench, X } from "lucide-react";
import { useEffect, useRef, useState } from "react";
import { Link, Navigate, NavLink, Outlet, useLocation, useNavigate } from "react-router";
import { Finder } from "../components/finder";
import { Footer, Loading, Logo, Problem } from "../components/ui";
import { api, useLive, useMe } from "../lib/api";
import { switchTheme } from "../lib/theme";
import type { Incident } from "../lib/types";

const groups = [
  { title: "Watch", pages: [{ to: "/overview", label: "Overview", icon: Compass }, { to: "/incidents", label: "Incidents", icon: TriangleAlert }, { to: "/goals", label: "Goals", icon: Target }] },
  { title: "Look inside", pages: [{ to: "/services", label: "Services", icon: Waypoints }, { to: "/traces", label: "Traces", icon: Radar }, { to: "/logs", label: "Logs", icon: ScrollText }] },
  { title: "Check from outside", pages: [{ to: "/monitors", label: "Monitors", icon: Activity }, { to: "/tests", label: "API tests", icon: FlaskConical }, { to: "/maintenance", label: "Planned work", icon: Wrench }] },
  { title: "Share", pages: [{ to: "/status-pages", label: "Status pages", icon: Megaphone }, { to: "/team", label: "Team", icon: Users }, { to: "/settings", label: "Settings", icon: Settings }] },
];
const round = "grid size-10 place-items-center rounded-lg text-muted hover:bg-sunk hover:text-ink";

function Navigation({ open }: { open: number }) {
  return (
    <nav aria-label="Main" className="space-y-5">
      {groups.map((group) => (
        <div key={group.title}><p className="px-3 pb-1.5 text-xs font-semibold text-muted">{group.title}</p>
          <ul className="space-y-0.5">{group.pages.map(({ to, label, icon: Icon }) => <li key={to}><NavLink to={to} className={({ isActive }) => `flex min-h-10 items-center gap-3 rounded-lg px-3 text-sm font-semibold ${isActive ? "bg-accent text-on-accent" : "text-ink hover:bg-sunk"}`}><Icon size={18} aria-hidden />{label}{to === "/incidents" && open > 0 && <span className="ml-auto rounded-full bg-down px-2 text-xs leading-5 font-bold text-page">{open}<span className="sr-only"> open</span></span>}</NavLink></li>)}</ul>
        </div>
      ))}
    </nav>
  );
}

export function Shell() {
  const me = useMe();
  if (me.isPending) return <div className="mx-auto max-w-6xl px-5"><Loading /></div>;
  if (me.error) return <div className="mx-auto max-w-xl px-5 py-20"><Problem error={me.error} /></div>;
  if (!me.data) return <Navigate to="/login" replace />;
  return <Inside name={me.data.name} team={me.data.teamName} isDemo={me.data.isDemo} isViewer={me.data.role === "Viewer"} />;
}

function Inside({ name, team, isDemo, isViewer }: { name: string; team: string; isDemo: boolean; isViewer: boolean }) {
  const client = useQueryClient();
  const navigate = useNavigate();
  const { pathname } = useLocation();
  const [finding, setFinding] = useState(false);
  const menu = useRef<HTMLDialogElement>(null);
  const open = useLive<Incident[]>("/incidents").data?.filter((incident) => !incident.resolvedAt).length ?? 0;
  useEffect(() => { menu.current?.close(); window.scrollTo(0, 0); }, [pathname]);
  useEffect(() => {
    const press = (event: KeyboardEvent) => { if ((event.ctrlKey || event.metaKey) && event.key === "k") { event.preventDefault(); setFinding(true); } };
    addEventListener("keydown", press);
    return () => removeEventListener("keydown", press);
  }, []);
  const leave = async () => { await api("/account/logout", "POST").catch(() => {}); client.clear(); client.setQueryData(["me"], null); void navigate("/"); };
  const tools = <><button type="button" aria-label="Switch between light and dark" className={round} onClick={switchTheme}><SunMoon size={19} aria-hidden /></button><button type="button" aria-label={`Sign out ${name}`} className={round} onClick={() => void leave()}><LogOut size={19} aria-hidden /></button></>;
  const find = <button type="button" onClick={() => setFinding(true)} className="flex min-h-10 w-full items-center gap-2.5 rounded-lg border border-line px-3 text-sm text-muted hover:border-muted"><Search size={16} aria-hidden />Find anything<kbd className="ml-auto hidden rounded bg-sunk px-1.5 font-mono text-xs lg:inline">Ctrl K</kbd></button>;
  return (
    <div className="lg:grid lg:grid-cols-[15.5rem_minmax(0,1fr)]">
      <a href="#content" className="sr-only focus:not-sr-only focus:fixed focus:top-3 focus:left-3 focus:z-30 focus:rounded-lg focus:bg-panel focus:px-4 focus:py-2 focus:text-ink">Skip to the content</a>
      <aside className="night sticky top-0 hidden h-screen flex-col gap-5 overflow-y-auto px-3 py-5 lg:flex">
        <div className="px-2"><Logo to="/overview" /></div>{find}<Navigation open={open} />
        <div className="mt-auto flex items-center gap-1 border-t border-line pt-3 pl-3"><p className="mr-auto min-w-0 text-sm"><span className="block truncate font-semibold">{name}</span><span className="block truncate text-xs text-muted">{team}</span></p>{tools}</div>
      </aside>
      <header className="night sticky top-0 z-20 flex items-center gap-2 px-4 py-2.5 lg:hidden"><Logo to="/overview" /><button type="button" aria-label="Find anything" className={`${round} ml-auto`} onClick={() => setFinding(true)}><Search size={20} aria-hidden /></button><button type="button" aria-label={open ? `Menu, ${open} open incidents` : "Menu"} className={`${round} relative`} onClick={() => menu.current?.showModal()}><Menu size={22} aria-hidden />{open > 0 && <span className="absolute top-1.5 right-1.5 size-2.5 rounded-full bg-down" />}</button></header>
      <dialog ref={menu} aria-label="Menu" className="night m-0 ml-auto h-dvh max-h-none w-[min(20rem,88vw)] max-w-none p-4"><div className="mb-4 flex items-center gap-1"><p className="mr-auto min-w-0 truncate font-semibold">{team}</p>{tools}<button type="button" aria-label="Close the menu" className={round} onClick={() => menu.current?.close()}><X size={20} aria-hidden /></button></div><Navigation open={open} /></dialog>
      <div className="flex min-h-screen min-w-0 flex-col">
        {isDemo && <p className="bg-late-soft px-5 py-2.5 text-sm text-late">This is a demo of a shop that does not exist. Its history and its requests are made up, and the checks from now on are real. It is deleted after a day. <Link to="/register" onClick={(event) => { event.preventDefault(); void leave().then(() => navigate("/register")); }} className="font-semibold underline underline-offset-4">Create an account</Link></p>}
        {isViewer && <p className="bg-sunk px-5 py-2 text-sm text-muted">You can look at everything here. To change something, ask an owner of the team for another role.</p>}
        <main id="content" className="mx-auto w-full max-w-6xl flex-1 px-4 py-8 sm:px-6"><Outlet /></main>
        <Footer />
      </div>
      {finding && <Finder pages={groups.flatMap((group) => group.pages)} onClose={() => setFinding(false)} />}
    </div>
  );
}
