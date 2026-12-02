import { useCallback, useEffect, useRef, useState } from "react";
import { appClient, stableJson } from "@/client/appClient";
import { getClientState, installConfirmed, useClientStore } from "@/client/clientStore";
import { useProjectionFailures } from "@/components/ProjectionBoundary";

/**
 * Selects a confirmed projection from the shared client store and queries it when it is missing or was
 * produced by a different payload. The store is the single source of truth: there is no per-component
 * copy, so events, commands and other screens that update the projection are always reflected here.
 */
export function useProjection<T>(method: string, payload?: unknown, explicitKey?: string, required = true) {
  const failures = useProjectionFailures();
  const projectionKey = explicitKey ?? `${method.replace(/\.(getSnapshot|refresh)$/, "")}.snapshot`;
  const domain = method.split(".", 1)[0];
  const payloadKey = stableJson(payload);
  const payloadRef = useRef(payload);
  payloadRef.current = payload;
  const confirmed = useClientStore((state) => state.confirmed[projectionKey] as T | undefined);
  const confirmedPayload = useClientStore((state) => state.confirmedPayload[projectionKey]);
  // Stale-while-revalidate: when an event invalidates the projection, keep showing the last confirmed value until
  // the refetch lands (dropping to null made screens flash their skeletons and tore down live sensors).
  const lastConfirmed = useRef<{ key: string; value: T } | null>(null);
  const identity = `${projectionKey}|${payloadKey}`;
  if (confirmed !== undefined) lastConfirmed.current = { key: identity, value: confirmed };
  const data = confirmed ?? (lastConfirmed.current?.key === identity ? lastConfirmed.current.value : null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(confirmed === undefined);

  const setData = useCallback((next: T) => {
    installConfirmed(projectionKey, domain, next);
  }, [domain, projectionKey]);

  const refresh = useCallback(async (force = false) => {
    const current = getClientState().confirmed[projectionKey];
    setLoading(force || current === undefined);
    // appClient.query installs the confirmed projection (with its payload identity) itself.
    setError(null);
    try {
    const result = await appClient.query<T>({
      name: method,
      payload: payloadRef.current,
      domain,
      projectionKey,
      // 0 disables the server's "not modified" shortcut for an explicit refresh.
      ifRevision: force ? 0 : undefined,
    });
    if (result.ok) setError(result.data == null ? "Backend returned no feature data" : null);
    else if (result.error.code !== "cancelled") setError(result.error.message);
    } catch (error) {
      setError(error instanceof Error ? error.message : String(error));
    } finally { setLoading(false); }
  }, [domain, method, projectionKey]);

  useEffect(() => {
    if (!required || !failures) return;
    if (error && !data) failures.report(identity, error, () => { void refresh(true); });
    else failures.clear(identity);
    return () => failures.clear(identity);
  }, [required, failures, identity, error, Boolean(data), refresh]);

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

/**
 * Reads a confirmed projection by key, keeping the last confirmed value while an invalidation refetches it, so a
 * screen never drops back to its loading skeleton (or tears down live state) between two valid snapshots.
 */
export function useConfirmedProjection<T>(projectionKey: string): T | null {
  const confirmed = useClientStore((state) => state.confirmed[projectionKey] as T | undefined);
  const last = useRef<{ key: string; value: T } | null>(null);
  if (confirmed !== undefined) last.current = { key: projectionKey, value: confirmed };
  return confirmed ?? (last.current?.key === projectionKey ? last.current.value : null);
}
