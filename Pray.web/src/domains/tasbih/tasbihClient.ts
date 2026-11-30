import { useCallback, useEffect, useState } from "react";
import { useConfirmedProjection } from "@/hooks/useProjection";
import { appClient } from "@/client/appClient";
import { getClientState, useClientStore } from "@/client/clientStore";

export type TasbihSnapshot = {
  count: number;
  currentPhrase: string;
  progressText: string;
  isPresetSelectionEnabled: boolean;
  selectedPresetId: string;
  presets: { id: string; name: string; repeatMode: string; items: { text: string; targetCount: number }[] }[];
  /** The view after one more tap, computed by Core; shown immediately on tap while the command confirms it. */
  next?: TasbihView;
  [key: string]: unknown;
};

type TasbihView = Pick<TasbihSnapshot, "count" | "currentPhrase" | "progressText" | "isPresetSelectionEnabled">;

const PROJECTION = "tasbih.snapshot";

export function useTasbih(): {
  data: TasbihSnapshot | null;
  loading: boolean;
  error?: string;
  refresh: () => Promise<void>;
  increment: () => Promise<void>;
  reset: () => Promise<void>;
  selectPreset: (id: string) => Promise<void>;
  invokeSettings: (action: string, payload: unknown) => Promise<boolean>;
} {
  const confirmed = useConfirmedProjection<TasbihSnapshot>(PROJECTION);
  // Optimistic tap: the confirmed snapshot already contains Core's "after one more tap" view, so a tap renders in
  // the same frame. The command's confirmed snapshot replaces it; on failure the confirmed state shows again.
  const [optimistic, setOptimistic] = useState<TasbihView | null>(null);
  const data = confirmed && optimistic ? { ...confirmed, ...optimistic } : confirmed;
  const request = useClientStore((state) => state.requests["query:tasbih.getSnapshot||"]);

  const refresh = useCallback(async () => {
    await appClient.query<TasbihSnapshot>({ name: "tasbih.getSnapshot", domain: "tasbih", projectionKey: PROJECTION });
  }, []);
  useEffect(() => { if (!getClientState().confirmed[PROJECTION]) void refresh(); }, [refresh]);

  const run = useCallback(async (name: string, payload?: unknown) => {
    await appClient.command<TasbihSnapshot>({ name, payload, domain: "tasbih", projectionKey: PROJECTION });
  }, []);

  return {
    data,
    loading: !data && (!request || request.status === "pending"),
    error: request?.error,
    refresh,
    increment: async () => {
      // Read the store, not the render: queued taps run before React re-renders the previous confirmation.
      const next = (getClientState().confirmed[PROJECTION] as TasbihSnapshot | undefined)?.next;
      if (next) setOptimistic(next);
      try {
        await run("tasbih.increment");
      } finally {
        setOptimistic(null);
      }
    },
    reset: () => run("tasbih.reset"),
    selectPreset: (id) => run("tasbih.selectPreset", { id }),
    invokeSettings: async (action, payload) => {
      const methods: Record<string, string> = {
        addTasbihPreset: "tasbih.addPreset",
        updateTasbihPreset: "tasbih.updatePreset",
        removeTasbihPreset: "tasbih.removePreset",
        addTasbihItem: "tasbih.addItem",
        updateTasbihItem: "tasbih.updateItem",
        moveTasbihItem: "tasbih.moveItem",
        removeTasbihItem: "tasbih.removeItem",
      };
      const result = await appClient.command<TasbihSnapshot>({ name: methods[action] ?? action, payload, domain: "tasbih", projectionKey: PROJECTION });
      return result.ok;
    },
  };
}
