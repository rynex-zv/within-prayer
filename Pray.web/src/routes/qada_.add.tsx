import { createFileRoute, useNavigate } from "@tanstack/react-router";
import { SettingsHeader } from "@/components/SettingsHeader";
import { usePageLog } from "@/hooks/usePageLog";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useAppStore } from "@/state/appStore";
import { useQada } from "@/domains/qada/qadaClient";
import { ADD_MODES, AddCard, PeriodsCard, useQadaUndo, type AddMode } from "@/components/qada/QadaCards";

type AddSearch = { mode?: AddMode; edit?: string };

/** Adding missed prayers, and the periods already added (edit or remove them here). */
export const Route = createFileRoute("/qada_/add")({
  head: () => ({ meta: [] }),
  validateSearch: (search: Record<string, unknown>): AddSearch => ({
    mode: ADD_MODES.includes(search.mode as AddMode) ? (search.mode as AddMode) : undefined,
    edit: typeof search.edit === "string" && search.edit ? search.edit : undefined,
  }),
  component: QadaAddPage,
});

function QadaAddPage() {
  usePageLog("qada-add");
  const t = useAppLabels();
  const direction = useAppStore((state) => state.direction);
  const navigate = useNavigate();
  const { mode, edit } = Route.useSearch();
  const qada = useQada();
  const { offerUndo, toast } = useQadaUndo(t, qada);
  const data = qada.data;
  const editing = edit ? data?.segments.find((segment) => segment.id === edit) ?? null : null;

  return (
    <div className="mx-auto flex w-full max-w-2xl flex-col gap-3" data-selector-name="qada-add:page" dir={direction}>
      <SettingsHeader title={editing ? t("qadaEditPeriod") : t("qadaAdd")} logPage="qada.add" backTo="/qada" />
      {!data ? <div className="h-80 animate-pulse rounded-xl bg-muted" /> : (
        <>
          {qada.error ? <div className="rounded-lg border border-border bg-card p-3 text-sm text-muted-foreground" role="status">{qada.error}</div> : null}
          <AddCard
            t={t}
            data={data}
            qada={qada}
            mode={mode ?? null}
            editing={editing}
            onMode={(next) => void navigate({ to: "/qada/add", search: { mode: next }, replace: true, resetScroll: false })}
            onDone={(snapshot, message) => {
              if (editing) void navigate({ to: "/qada/add", search: { mode }, replace: true, resetScroll: false });
              offerUndo(snapshot, message);
            }}
          />
          {data.segments.length ? (
            <PeriodsCard
              t={t}
              data={data}
              qada={qada}
              onEdit={(segment) => {
                void navigate({ to: "/qada/add", search: { mode: segment.method === "full" ? "period" : "estimate", edit: segment.id }, replace: true });
                window.scrollTo({ top: 0, behavior: "smooth" });
              }}
            />
          ) : null}
        </>
      )}
      {toast}
    </div>
  );
}
