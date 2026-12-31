import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { Link, useNavigate } from "react-router";
import { Button, buttonClass, Dialog, Field, PageHead, Panel, Problem } from "../components/ui";
import { api, fieldsOf, useMe } from "../lib/api";
import type { Me } from "../lib/types";

function Alerts({ me }: { me: Me }) {
  const client = useQueryClient();
  const [email, setEmail] = useState(me.emailAlerts);
  const [webhook, setWebhook] = useState(me.webhookUrl ?? "");
  const save = useMutation({ mutationFn: () => api<Me>("/account/alerts", "PUT", { emailAlerts: email, webhookUrl: webhook.trim() || null }), onSuccess: (next) => client.setQueryData(["me"], next) });
  const test = useMutation({ mutationFn: () => api("/account/alerts/test", "POST") });
  const confirm = useMutation({ mutationFn: () => api("/account/confirmation", "POST") });
  if (me.isDemo) return <p className="p-5 text-muted">The demo sends no alerts. With an account, they go to Discord, Slack, your own webhook or your email.</p>;
  return (
    <form className="space-y-5 p-5" onSubmit={(event) => { event.preventDefault(); save.mutate(); }}>
      <Field label="Webhook" hint={me.role === "Owner" ? "For the whole team. An address from Discord or Slack, or one of your own that takes JSON." : "Only an owner of the team can change it."} error={fieldsOf(save.error).webhookUrl}>{(props) => <input {...props} type="url" maxLength={2000} disabled={me.role !== "Owner"} value={webhook} onChange={(event) => { setWebhook(event.target.value); save.reset(); test.reset(); }} placeholder="https://discord.com/api/webhooks/…" />}</Field>
      <div>
        <label className={`flex items-start gap-3 ${me.canSendEmail ? "cursor-pointer" : ""}`}><input type="checkbox" checked={email && me.canSendEmail} disabled={!me.canSendEmail} onChange={(event) => { setEmail(event.target.checked); save.reset(); }} className="mt-0.5 size-4 accent-accent" /><span><span className="block text-sm font-semibold">Email to {me.email}</span><span className="text-sm text-muted">{me.canSendEmail ? me.emailConfirmed ? "The address is confirmed." : "It has to be confirmed first." : "This installation can't send emails."}</span></span></label>
        {me.canSendEmail && !me.emailConfirmed && <div className="mt-2 ml-7">{confirm.isSuccess ? <p role="status" className="text-sm">The link is on its way.</p> : <Button look="plain" busy={confirm.isPending} onClick={() => confirm.mutate()}>Send me the link</Button>}<Problem error={confirm.error} /></div>}
      </div>
      <Problem error={save.error ?? test.error} />
      <div className="flex flex-wrap items-center gap-3"><Button type="submit" busy={save.isPending}>Save</Button><Button look="plain" busy={test.isPending} disabled={me.role !== "Owner" || !me.webhookUrl || me.webhookUrl !== webhook.trim()} onClick={() => test.mutate()}>Send a test</Button><span role="status" className="text-sm text-muted">{test.isSuccess ? "The test has arrived." : save.isSuccess ? "Saved." : ""}</span></div>
    </form>
  );
}

export function Settings() {
  const me = useMe().data;
  const client = useQueryClient();
  const navigate = useNavigate();
  const [leaving, setLeaving] = useState(false);
  const remove = useMutation({ mutationFn: (password: string) => api("/account/delete", "POST", { password }), onSuccess: () => { client.clear(); client.setQueryData(["me"], null); void navigate("/"); } });
  if (!me) return null;
  return (
    <>
      <PageHead title="Settings" action={me.role === "Owner" && <Link to="/connect" className={buttonClass("plain")}>Keys for traces</Link>}>{me.isDemo ? "Demo account" : `${me.name}, ${me.email}`}</PageHead>
      <div className="max-w-2xl space-y-5">
        <Panel title="Alerts"><Alerts me={me} /></Panel>
        <Panel title="Delete the account"><div className="p-5"><p className="mb-4 text-muted">When nobody else is in the team, its monitors, traces and status pages are deleted with it.</p><Button look="danger" onClick={() => setLeaving(true)}>Delete account</Button></div></Panel>
      </div>
      {leaving && <Dialog title="Delete the account?" onClose={() => setLeaving(false)}>
        <form className="space-y-5" onSubmit={(event) => { event.preventDefault(); remove.mutate(me.isDemo ? "demo" : String(new FormData(event.currentTarget).get("password"))); }}>
          <p className="text-muted">It is deleted right away. This can't be undone.</p>
          {!me.isDemo && <Field label="Your password" error={fieldsOf(remove.error).password}>{(props) => <input {...props} name="password" type="password" autoComplete="current-password" required />}</Field>}
          <Problem error={remove.error} /><div className="flex justify-end gap-2"><Button look="plain" onClick={() => setLeaving(false)}>Keep it</Button><Button look="danger" type="submit" busy={remove.isPending}>Delete account</Button></div>
        </form>
      </Dialog>}
    </>
  );
}
