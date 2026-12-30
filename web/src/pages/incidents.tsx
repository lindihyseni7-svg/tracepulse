import { IncidentList } from "../components/incident-list";
import { Loading, PageHead, Panel, Problem } from "../components/ui";
import { useLive } from "../lib/api";
import type { Incident } from "../lib/types";

export function Incidents() {
  const list = useLive<Incident[]>("/incidents");
  const open = list.data?.filter((item) => !item.resolvedAt) ?? [];
  return (
    <>
      <PageHead title="Incidents">An incident begins after two failed checks in a row and ends with the first good one.</PageHead>
      {!list.data ? list.error ? <Problem error={list.error} /> : <Loading /> : <div className="space-y-5">
        {open.length > 0 && <Panel title="Open now" className="border-down/50"><IncidentList items={open} empty="" /></Panel>}
        <Panel title="Before"><IncidentList items={list.data.filter((item) => item.resolvedAt)} empty="Nothing went down so far." /></Panel>
      </div>}
    </>
  );
}
