import { useQueryClient } from "@tanstack/react-query";
import { Activity, LogOut, Megaphone, Settings, SunMoon, TriangleAlert } from "lucide-react";
import { Link, Navigate, NavLink, Outlet, useNavigate } from "react-router";
import { Footer, Loading, Logo, Problem } from "../components/ui";
import { api, useMe } from "../lib/api";
import { switchTheme } from "../lib/theme";

const pages = [{ to: "/monitors", label: "Monitors", icon: Activity }, { to: "/incidents", label: "Incidents", icon: TriangleAlert }, { to: "/status-pages", label: "Status pages", icon: Megaphone }, { to: "/settings", label: "Settings", icon: Settings }];
const round = "grid size-10 place-items-center rounded-lg text-muted hover:bg-sunk hover:text-ink";

export function Shell() {
  const me = useMe();
  const client = useQueryClient();
  const navigate = useNavigate();
  if (me.isPending) return <div className="mx-auto max-w-6xl px-5"><Loading /></div>;
  if (me.error) return <div className="mx-auto max-w-xl px-5 py-20"><Problem error={me.error} /></div>;
  if (!me.data) return <Navigate to="/login" replace />;
  const leave = async () => { await api("/account/logout", "POST").catch(() => {}); client.clear(); client.setQueryData(["me"], null); void navigate("/"); };
  return (
    <div className="flex min-h-screen flex-col">
      <a href="#content" className="sr-only focus:not-sr-only focus:fixed focus:top-3 focus:left-3 focus:z-20 focus:rounded-lg focus:bg-panel focus:px-4 focus:py-2">Skip to the content</a>
      <header className="border-b border-line bg-panel"><div className="mx-auto flex max-w-6xl flex-wrap items-center gap-x-8 px-5">
        <div className="py-3.5"><Logo /></div>
        <nav aria-label="Main" className="order-last -mx-5 flex w-[calc(100%+2.5rem)] gap-1 overflow-x-auto px-3 sm:order-none sm:mx-0 sm:w-auto sm:px-0">
          {pages.map(({ to, label, icon: Icon }) => <NavLink key={to} to={to} className={({ isActive }) => `flex shrink-0 items-center gap-2 border-b-2 px-3 py-4 text-sm font-semibold ${isActive ? "border-accent text-ink" : "border-transparent text-muted hover:text-ink"}`}><Icon size={17} aria-hidden />{label}</NavLink>)}
        </nav>
        <div className="ml-auto flex items-center gap-1"><button type="button" aria-label="Switch between light and dark" className={round} onClick={switchTheme}><SunMoon size={19} aria-hidden /></button><button type="button" aria-label={`Sign out ${me.data.name}`} className={round} onClick={() => void leave()}><LogOut size={19} aria-hidden /></button></div>
      </div></header>
      {me.data.isDemo && <p className="bg-late-soft px-5 py-2.5 text-center text-sm text-late">This is a demo. Its history is made up, and the checks from now on are real. It is deleted after a day. <Link to="/register" onClick={(event) => { event.preventDefault(); void leave().then(() => navigate("/register")); }} className="font-semibold underline underline-offset-4">Create an account</Link></p>}
      <main id="content" className="mx-auto w-full max-w-6xl flex-1 px-5 py-10"><Outlet /></main>
      <Footer />
    </div>
  );
}
