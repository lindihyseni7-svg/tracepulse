import { CircleAlert, CircleCheck, CircleDashed, CirclePause, LoaderCircle, X } from "lucide-react";
import { useEffect, useId, useRef, type ComponentProps, type ReactNode } from "react";
import { Link } from "react-router";
import type { State } from "../lib/types";

const looks = {
  main: "bg-accent text-on-accent hover:opacity-90",
  plain: "border border-line bg-panel hover:border-muted",
  quiet: "text-muted hover:bg-sunk hover:text-ink",
  danger: "border border-down/40 bg-panel text-down hover:bg-down-soft",
};
export const buttonClass = (look: keyof typeof looks = "main") =>
  `inline-flex min-h-10 items-center justify-center gap-2 rounded-lg px-4 text-sm font-semibold transition disabled:opacity-50 ${looks[look]}`;

export function Button({ look = "main", busy, children, className = "", ...rest }: ComponentProps<"button"> & { look?: keyof typeof looks; busy?: boolean }) {
  return <button type="button" {...rest} disabled={rest.disabled || busy} className={`${buttonClass(look)} ${className}`}>{busy && <LoaderCircle size={16} className="animate-spin" aria-hidden />}{children}</button>;
}

export const inputClass = "min-h-10 w-full rounded-lg border border-line bg-panel px-3 py-2 text-sm placeholder:text-muted aria-invalid:border-down";

export function Field({ label, hint, error, children }: { label: string; hint?: string; error?: string; children: (props: { id: string; "aria-describedby": string | undefined; "aria-invalid": boolean | undefined; className: string }) => ReactNode }) {
  const id = useId();
  const text = error ?? hint;
  return (
    <div className="space-y-1.5">
      <label htmlFor={id} className="block text-sm font-semibold">{label}</label>
      {children({ id, "aria-describedby": text ? `${id}-text` : undefined, "aria-invalid": error ? true : undefined, className: inputClass })}
      {text && <p id={`${id}-text`} className={`text-sm ${error ? "text-down" : "text-muted"}`}>{text}</p>}
    </div>
  );
}

export function Problem({ error }: { error: Error | null }) {
  return error && <p role="alert" className="flex items-start gap-2 rounded-lg bg-down-soft px-3 py-2.5 text-sm text-down"><CircleAlert size={18} className="shrink-0" aria-hidden />{error.message}</p>;
}

const states = {
  Up: { text: "Up", icon: CircleCheck, color: "text-up" },
  Down: { text: "Down", icon: CircleAlert, color: "text-down" },
  Pending: { text: "Waiting", icon: CircleDashed, color: "text-muted" },
  Paused: { text: "Paused", icon: CirclePause, color: "text-muted" },
};
export function StateMark({ state, paused = false }: { state: State | "Paused"; paused?: boolean }) {
  const { text, icon: Icon, color } = states[paused ? "Paused" : state];
  return <span className={`inline-flex items-center gap-1.5 text-sm font-semibold ${color}`}><Icon size={17} aria-hidden />{text}</span>;
}

export function Panel({ title, action, children, className = "" }: { title?: string; action?: ReactNode; children: ReactNode; className?: string }) {
  return (
    <section className={`rounded-2xl border border-line bg-panel ${className}`}>
      {title && <header className="flex flex-wrap items-center justify-between gap-3 px-5 pt-5"><h2 className="text-lg font-bold">{title}</h2>{action}</header>}
      {children}
    </section>
  );
}

export function PageHead({ title, children, action }: { title: string; children?: ReactNode; action?: ReactNode }) {
  useEffect(() => { document.title = `${title} · TracePulse`; }, [title]);
  return <header className="mb-7 flex flex-wrap items-end justify-between gap-4"><div><h1 className="text-3xl font-bold tracking-tight">{title}</h1>{children && <div className="mt-1.5 text-muted">{children}</div>}</div>{action && <div className="flex flex-wrap gap-2">{action}</div>}</header>;
}

export const Loading = () => <p role="status" className="flex items-center gap-2 py-16 text-muted"><LoaderCircle size={18} className="animate-spin" aria-hidden />Loading</p>;

export function Empty({ title, children, action }: { title: string; children: ReactNode; action?: ReactNode }) {
  return <div className="rounded-2xl border border-dashed border-muted/50 px-6 py-14 text-center"><h2 className="text-lg font-bold">{title}</h2><p className="mx-auto mt-1.5 mb-5 max-w-md text-muted">{children}</p>{action}</div>;
}

/** The browser keeps the focus inside, closes with Escape and gives the focus back. */
export function Dialog({ title, onClose, children }: { title: string; onClose: () => void; children: ReactNode }) {
  const dialog = useRef<HTMLDialogElement>(null);
  const id = useId();
  useEffect(() => { const element = dialog.current; element?.showModal(); return () => element?.close(); }, []);
  return (
    <dialog ref={dialog} aria-labelledby={id} onCancel={(event) => { event.preventDefault(); onClose(); }} className="w-[min(34rem,calc(100vw-2rem))] rounded-2xl border border-line bg-panel p-0 text-ink shadow-2xl">
      <div className="flex items-center justify-between px-6 pt-5"><h2 id={id} className="text-xl font-bold">{title}</h2><button type="button" aria-label="Close" onClick={onClose} className="grid size-10 place-items-center rounded-lg text-muted hover:bg-sunk"><X size={20} aria-hidden /></button></div>
      <div className="p-6 pt-4">{children}</div>
    </dialog>
  );
}

export function Confirm({ title, text, action, busy, error, onYes, onClose }: { title: string; text: string; action: string; busy: boolean; error: Error | null; onYes: () => void; onClose: () => void }) {
  return <Dialog title={title} onClose={onClose}><p className="mb-5 text-muted">{text}</p><Problem error={error} /><div className="mt-5 flex justify-end gap-2"><Button look="plain" onClick={onClose}>Keep it</Button><Button look="danger" busy={busy} onClick={onYes}>{action}</Button></div></Dialog>;
}

export function Logo({ to = "/" }: { to?: string }) {
  return <Link to={to} className="flex items-center gap-2.5 text-lg font-extrabold tracking-tight"><img src="/icon.svg" alt="" width={30} height={30} />TracePulse</Link>;
}

export function Footer() {
  return (
    <footer className="mx-auto flex w-full max-w-6xl flex-wrap items-center justify-between gap-3 px-5 py-8 text-sm text-muted">
      <p>Built by <a href="https://arlindhyseni.online" className="font-semibold text-ink underline underline-offset-4">Arlind Hyseni</a></p>
      <p className="flex gap-5"><Link to="/" className="hover:text-ink">Home</Link><a href="/openapi/v1.json" className="hover:text-ink">API description</a></p>
    </footer>
  );
}
