import { useMutation } from "@tanstack/react-query";
import { ArrowRight, CircleAlert, CircleCheck } from "lucide-react";
import { api, fieldsOf } from "../lib/api";
import { ms, showDay } from "../lib/format";
import type { Look } from "../lib/types";
import { Button, Problem } from "./ui";

const parts = [["nameMs", "Finding the address", "bg-s6"], ["connectMs", "Connecting", "bg-s2"], ["secureMs", "Securing", "bg-s3"], ["waitMs", "Waiting for the first byte", "bg-s0"], ["loadMs", "Loading", "bg-s4"]] as const;

/** One real check of any public address, without an account. */
export function LookBox() {
  const look = useMutation({ mutationFn: (url: string) => api<Look>("/look", "POST", { url }) });
  const found = look.data;
  let begin = 0;
  const rows = found ? parts.flatMap(([key, text, color]) => { const value = found[key]; if (value === null) return []; const row = { text, color, value, begin }; begin += value; return [row]; }) : [];
  const whole = Math.max(1, begin);
  return (
    <div>
      <form className="flex max-w-xl flex-col gap-2 sm:flex-row" onSubmit={(event) => { event.preventDefault(); look.mutate(String(new FormData(event.currentTarget).get("url"))); }}>
        <input name="url" required maxLength={2000} aria-label="Address to check" autoCapitalize="none" autoCorrect="off" spellCheck={false} placeholder="your-site.com" className="min-h-12 min-w-0 flex-1 rounded-lg border border-line bg-panel/85 px-4 text-base placeholder:text-muted" />
        <Button type="submit" busy={look.isPending} className="min-h-12 px-6 text-base">Check it now<ArrowRight size={18} aria-hidden /></Button>
      </form>
      <div className="mt-3 max-w-xl"><Problem error={look.error && new Error(fieldsOf(look.error).url ?? look.error.message)} /></div>
      {found && <div role="status" className="rise mt-4 max-w-xl rounded-xl border border-line bg-panel/95 p-5">
        <p className="flex items-start gap-2.5 font-bold">{found.error ? <CircleAlert size={21} className="mt-0.5 shrink-0 text-down" aria-hidden /> : <CircleCheck size={21} className="mt-0.5 shrink-0 text-up" aria-hidden />}<span className="min-w-0 break-words">{found.error ?? `It answers with ${found.status} in ${ms(found.totalMs)}`}<span className="block text-sm font-normal break-all text-muted">{found.url}{found.redirectsTo && ` leads to ${found.redirectsTo}`}</span></span></p>
        {rows.length > 0 && <ul className="mt-4 space-y-2 text-sm">{rows.map((row, index) => <li key={row.text} className="grid grid-cols-[9.5rem_minmax(0,1fr)_4rem] items-center gap-3 sm:grid-cols-[12rem_minmax(0,1fr)_4rem]"><span className="text-muted">{row.text}</span><span className="relative h-2.5 rounded-full bg-sunk" aria-hidden><span className={`grow absolute inset-y-0 min-w-[3px] rounded-full ${row.color}`} style={{ left: `${(row.begin / whole) * 100}%`, width: `${(row.value / whole) * 100}%`, animationDelay: `${index * 0.12}s` }} /></span><span className="text-right font-semibold tabular-nums">{ms(row.value)}</span></li>)}</ul>}
        {found.certificateExpiresAt && <p className="mt-3 text-sm text-muted">The certificate is valid until {showDay(found.certificateExpiresAt)}.</p>}
      </div>}
    </div>
  );
}
