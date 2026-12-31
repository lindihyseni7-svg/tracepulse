import { useQuery } from "@tanstack/react-query";
import { api } from "./api";
import type { Service, ServiceMap } from "./types";

const looks = [
  { bg: "bg-s0", fill: "fill-s0" }, { bg: "bg-s1", fill: "fill-s1" }, { bg: "bg-s2", fill: "fill-s2" }, { bg: "bg-s3", fill: "fill-s3" },
  { bg: "bg-s4", fill: "fill-s4" }, { bg: "bg-s5", fill: "fill-s5" }, { bg: "bg-s6", fill: "fill-s6" }, { bg: "bg-s7", fill: "fill-s7" },
];

/** A service keeps its color on every page. After the seventh, the rest share a gray. */
export function useServiceColors() {
  const names = useQuery({ queryKey: ["service-names"], queryFn: async () => (await api<ServiceMap>("/services?range=15m")).services.map((service) => service.name), staleTime: 60_000 }).data ?? [];
  return (name: string) => { const place = names.indexOf(name); return looks[place < 0 || place > 6 ? 7 : place]!; };
}

export type Health = "bad" | "good" | "quiet";
export const healthOf = (service: Service): Health => (service.incidentId || (service.requests >= 10 && (service.errors / service.requests) * 100 > service.maxErrorPercent) ? "bad" : service.requests === 0 ? "quiet" : "good");
