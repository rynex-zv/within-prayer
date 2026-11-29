import { useCallback, useEffect, useRef, useState } from "react";
import { appClient, stableJson } from "@/client/appClient";
import { getClientState, installConfirmed, useClientStore } from "@/client/clientStore";

/**
 * Selects a confirmed projection from the shared client store and queries it when it is missing or was
 * produced by a different payload. The store is the single source of truth: there is no per-component
 * copy, so events, commands and other screens that update the projection are always reflected here.
 */
export function useProjection<T>(method: string, payload?: unknown, explicitKey?: string) {
  const projectionKey = explicitKey ?? `${method.replace(/\.(getSnapshot|refresh)$/, "")}.snapshot`;
  const domain = method.split(".", 1)[0];
  const payloadKey = stableJson(payload);
  const payloadRef = useRef(payload);
  payloadRef.current = payload;
  const confirmed = useClientStore((state) => state.confirmed[projectionKey] as T | undefined);
  const confirmedPayload = useClientStore((state) => state.confirmedPayload[projectionKey]);
  const data = confirmed ?? null;
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(confirmed === undefined);

  const setData = useCallback((next: T) => {
    installConfirmed(projectionKey, domain, next);
  }, [domain, projectionKey]);

  const refresh = useCallback(async (force = false) => {
    const current = getClientState().confirmed[projectionKey];
    setLoading(force || current === undefined);
    // appClient.query installs the confirmed projection (with its payload identity) itself.
    const result = await appClient.query<T>({
      name: method,
      payload: payloadRef.current,
      domain,
      projectionKey,
      // 0 disables the server's "not modified" shortcut for an explicit refresh.
      ifRevision: force ? 0 : undefined,
    });
    if (result.ok) setError(null);
    else if (result.error.code !== "cancelled") setError(result.error.message);
    setLoading(false);
  }, [domain, method, projectionKey]);

  useEffect(() => {
    // Fetch when nothing is confirmed yet, or the confirmed projection belongs to another payload
    // (calendar month, settings section, …). Projections installed by commands/events carry no payload
    // identity and are accepted as current for the default (empty) payload.
    const missing = confirmed === undefined;
    const otherPayload = confirmedPayload !== undefined && confirmedPayload !== payloadKey;
    if (missing || otherPayload) void refresh(false);
  }, [confirmed === undefined, confirmedPayload, payloadKey, refresh]);

  return { data, error, loading: loading && !data, refresh, setData };
}
