import { useQuery } from "@tanstack/react-query";
import type { Me } from "./types";

/** An answer that is not good. The fields say which input was wrong. */
export class ApiError extends Error {
  constructor(readonly status: number, message: string, readonly fields: Record<string, string> = {}) { super(message); }
}

export async function api<T = void>(path: string, method = "GET", body?: unknown): Promise<T> {
  const response = await fetch(`/api${path}`, { method, headers: body === undefined ? {} : { "content-type": "application/json" }, body: body === undefined ? undefined : JSON.stringify(body) })
    .catch(() => { throw new ApiError(0, "The server can't be reached. Check your connection and try again."); });
  const text = await response.text();
  if (response.ok) return (text ? JSON.parse(text) : null) as T;
  let problem: { detail?: string; errors?: Record<string, string[]> } = {};
  try { problem = JSON.parse(text); } catch { /* Not every error comes from the app itself. */ }
  // The server writes the names of fields in its own way: "Name" or "name".
  const fields = Object.fromEntries(Object.entries(problem.errors ?? {}).map(([name, messages]) => [name.charAt(0).toLowerCase() + name.slice(1), messages[0] ?? ""]));
  throw new ApiError(response.status, problem.detail ?? (Object.keys(fields).length ? "Please check the marked fields." : response.status === 404 ? "This does not exist any more." : "Something went wrong. Please try again."), fields);
}

export const fieldsOf = (error: unknown) => (error instanceof ApiError ? error.fields : {});

/** Null when nobody is signed in. */
export const useMe = () => useQuery({ queryKey: ["me"], queryFn: () => api<Me | null>("/account"), staleTime: 60_000 });

/** Data that changes by itself while the page is open. Without a path, nothing is asked. */
export const useLive = <T,>(path: string | null) => useQuery({ queryKey: [path], queryFn: () => api<T>(path!), refetchInterval: 10_000, enabled: path !== null });
