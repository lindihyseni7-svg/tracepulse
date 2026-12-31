import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useEffect, useRef, useState, type FormEvent, type ReactNode } from "react";
import { Link, Navigate, useNavigate } from "react-router";
import lighthouse from "../images/lighthouse.webp";
import { Button, buttonClass, Field, Loading, Logo, PageHead, Problem } from "../components/ui";
import { api, fieldsOf, useMe } from "../lib/api";
import type { Me, Role } from "../lib/types";

const Page = ({ title, text, children }: { title: string; text?: ReactNode; children: ReactNode }) => (
  <div className="grid grid-cols-1 min-h-screen lg:grid-cols-[minmax(0,1fr)_minmax(0,1.1fr)]">
    <main className="mx-auto w-full max-w-md px-5 py-10"><Logo /><div className="pt-14"><PageHead title={title}>{text}</PageHead>{children}</div></main>
    <div className="night relative hidden overflow-hidden lg:block"><img src={lighthouse} alt="" className="absolute inset-0 size-full object-cover object-[60%_50%]" /></div>
  </div>
);
const token = () => window.location.hash.slice(1);
const valuesOf = (event: FormEvent<HTMLFormElement>) => { event.preventDefault(); return Object.fromEntries(new FormData(event.currentTarget)); };

function useSignIn(path: string) {
  const client = useQueryClient();
  const navigate = useNavigate();
  return useMutation({
    mutationFn: (values: object) => api<Me>(path, "POST", values),
    onSuccess: (me) => { client.clear(); client.setQueryData(["me"], me); void navigate("/overview", { replace: true }); },
  });
}

export function Login() {
  const signIn = useSignIn("/auth/login");
  if (useMe().data && signIn.isIdle) return <Navigate to="/overview" replace />;
  return (
    <Page title="Sign in" text={<>No account yet? <Link to="/register" className="font-semibold text-accent underline underline-offset-4">Create one</Link></>}>
      <form className="space-y-5" onSubmit={(event) => signIn.mutate(valuesOf(event))}>
        <Field label="Email">{(props) => <input {...props} name="email" type="email" autoComplete="email" required placeholder="ana@example.com" />}</Field>
        <Field label="Password">{(props) => <input {...props} name="password" type="password" autoComplete="current-password" required />}</Field>
        <Problem error={signIn.error} />
        <Button type="submit" busy={signIn.isPending} className="w-full">Sign in</Button>
        <p className="text-sm"><Link to="/forgot" className="text-muted underline underline-offset-4">I forgot my password</Link></p>
      </form>
    </Page>
  );
}

export function Register() {
  const signUp = useSignIn("/auth/register");
  const wrong = fieldsOf(signUp.error);
  // The secret of an invitation stands behind the #, so it never reaches the log of a server.
  const [secret] = useState(token);
  const invite = useQuery({ queryKey: ["invite", secret], queryFn: () => api<{ team: string; role: Role }>(`/auth/invite/${encodeURIComponent(secret)}`), enabled: !!secret, retry: false });
  if (useMe().data && signUp.isIdle) return <Navigate to="/overview" replace />;
  return (
    <Page title={invite.data ? `Join ${invite.data.team}` : "Create an account"} text={<>You have one already? <Link to="/login" className="font-semibold text-accent underline underline-offset-4">Sign in</Link></>}>
      <form className="space-y-5" onSubmit={(event) => signUp.mutate({ ...valuesOf(event), invite: secret || null })}>
        {invite.data && <p className="rounded-lg bg-sunk px-4 py-3 text-sm">You were invited as <strong>{invite.data.role}</strong>.</p>}
        {invite.error && <Problem error={new Error("This invitation does not work any more. Ask for a new one, or open this page without it.")} />}
        <Field label="Your name" error={wrong.name}>{(props) => <input {...props} name="name" autoComplete="name" required maxLength={80} placeholder="Ana Krasniqi" />}</Field>
        <Field label="Email" hint="You sign in with it." error={wrong.email}>{(props) => <input {...props} name="email" type="email" autoComplete="email" required placeholder="ana@example.com" />}</Field>
        <Field label="Password" hint="At least 10 characters." error={wrong.password}>{(props) => <input {...props} name="password" type="password" autoComplete="new-password" required minLength={10} maxLength={200} />}</Field>
        <Problem error={signUp.error} />
        <Button type="submit" busy={signUp.isPending} className="w-full">Create account</Button>
      </form>
    </Page>
  );
}

export function Forgot() {
  const ask = useMutation({ mutationFn: (values: object) => api("/auth/forgot", "POST", values) });
  return (
    <Page title="Forgot your password?" text="You get a link by email to choose a new one.">
      {ask.isSuccess ? <p role="status">If there is an account with this address, the link is on its way. It works for one hour.</p> : (
        <form className="space-y-5" onSubmit={(event) => ask.mutate(valuesOf(event))}>
          <Field label="Email">{(props) => <input {...props} name="email" type="email" autoComplete="email" required placeholder="ana@example.com" />}</Field>
          <Problem error={ask.error} /><Button type="submit" busy={ask.isPending} className="w-full">Send the link</Button>
        </form>
      )}
      <p className="mt-6 text-sm"><Link to="/login" className="text-muted underline underline-offset-4">Back to sign in</Link></p>
    </Page>
  );
}


export function Reset() {
  const save = useSignIn("/auth/reset");
  return (
    <Page title="Choose a new password" text="It ends all other sessions.">
      <form className="space-y-5" onSubmit={(event) => save.mutate({ ...valuesOf(event), token: token() })}>
        <Field label="New password" hint="At least 10 characters." error={fieldsOf(save.error).password}>{(props) => <input {...props} name="password" type="password" autoComplete="new-password" required minLength={10} maxLength={200} />}</Field>
        <Problem error={save.error} /><Button type="submit" busy={save.isPending} className="w-full">Save and sign in</Button>
      </form>
    </Page>
  );
}

export function ConfirmEmail() {
  const client = useQueryClient();
  const { mutate, isSuccess, error } = useMutation({ mutationFn: () => api("/auth/confirm", "POST", { token: token() }), onSuccess: () => client.invalidateQueries({ queryKey: ["me"] }) });
  const started = useRef(false);
  useEffect(() => { if (!started.current) { started.current = true; mutate(); } }, [mutate]);
  return <Page title="Your email address">{isSuccess ? <p role="status">It is confirmed. Alerts can be sent to it now.</p> : error ? <Problem error={error} /> : <Loading />}<p className="mt-6"><Link to="/settings" className={buttonClass("plain")}>Go to the settings</Link></p></Page>;
}
