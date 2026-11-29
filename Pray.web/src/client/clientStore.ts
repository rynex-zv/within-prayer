import { useSyncExternalStore } from "react";

export type RequestState = { status: "idle" | "pending" | "success" | "error" | "cancelled"; requestId?: string; error?: string; startedAt?: number; completedAt?: number };
export type OptimisticOperation = { key: string; domain: string; value: unknown; startedAt: number };

export type ClientState = {
  confirmed: Record<string, unknown>;
  /** Stable payload identity of the query that produced each confirmed projection. */
  confirmedPayload: Record<string, string>;
  revisions: { global: number; domains: Record<string, number>; eventSequence: number };
  optimistic: Record<string, OptimisticOperation>;
  requests: Record<string, RequestState>;
  ui: Record<string, unknown>;
};

const initialState: ClientState = {
  confirmed: {},
  confirmedPayload: {},
  revisions: { global: 0, domains: {}, eventSequence: 0 },
  optimistic: {},
  requests: {},
  ui: {},
};

let state = initialState;
const listeners = new Set<() => void>();
const SETTINGS_DEPENDENT_PROJECTIONS = ["today.snapshot", "calendar.snapshot", "qibla.snapshot"];

export function getClientState(): ClientState { return state; }
export function subscribeClientState(listener: () => void): () => void { listeners.add(listener); return () => listeners.delete(listener); }
export function useClientStore<T>(selector: (value: ClientState) => T): T {
  return useSyncExternalStore(subscribeClientState, () => selector(state), () => selector(state));
}

/**
 * Stores a confirmed projection. Revisions are owned by the backend (Core/native AppRevisionCoordinator)
 * and only ever change through bootstrap or sequenced events; inventing client-side revisions made the
 * client drop real server events and send meaningless `ifRevision` values.
 */
export function installConfirmed(key: string, _domain: string, value: unknown, payloadKey?: string): number {
  const confirmedPayload = payloadKey === undefined
    ? state.confirmedPayload
    : { ...state.confirmedPayload, [key]: payloadKey };
  state = { ...state, confirmed: { ...state.confirmed, [key]: value }, confirmedPayload };
  emit();
  return state.revisions.global;
}

export function installBootstrap(
  projections: Record<string, unknown>,
  revisions: { global: number; domains: Record<string, number>; eventSequence: number },
): void {
  const confirmed = { ...state.confirmed };
  const confirmedPayload = { ...state.confirmedPayload };
  for (const [name, value] of Object.entries(projections)) {
    confirmed[`${name}.snapshot`] = value;
    confirmedPayload[`${name}.snapshot`] = "";
  }
  state = { ...state, confirmed, confirmedPayload, revisions: { global: revisions.global, domains: { ...revisions.domains }, eventSequence: revisions.eventSequence } };
  emit();
}

export function applyAppEvent(event: { sequence: number; domain: string; revision: number; payload?: unknown; invalidationKey?: string }, preservedProjectionKey?: string): boolean {
  if (event.sequence <= state.revisions.eventSequence) return false;
  const currentDomainRevision = state.revisions.domains[event.domain] ?? 0;
  if (event.revision < currentDomainRevision) return false;
  let confirmed = state.confirmed;
  const payload = event.payload as { projectionKey?: string; data?: unknown } | undefined;
  if (payload?.projectionKey) confirmed = { ...confirmed, [payload.projectionKey]: payload.data };
  else if (event.invalidationKey) {
    confirmed = { ...confirmed };
    for (const key of Object.keys(confirmed)) {
      if (key !== preservedProjectionKey && key.startsWith(`${event.domain}.`)) delete confirmed[key];
    }
  }
  if (event.domain === "settings" || event.domain === "location") {
    if (confirmed === state.confirmed) confirmed = { ...confirmed };
    for (const key of SETTINGS_DEPENDENT_PROJECTIONS) if (key !== preservedProjectionKey) delete confirmed[key];
  }
  state = {
    ...state,
    confirmed,
    revisions: {
      global: Math.max(state.revisions.global, event.revision),
      domains: { ...state.revisions.domains, [event.domain]: event.revision },
      eventSequence: event.sequence,
    },
  };
  emit();
  return true;
}

export function setRequest(key: string, request: RequestState): void {
  state = { ...state, requests: { ...state.requests, [key]: request } };
  emit();
}

export function setOptimistic(id: string, operation?: OptimisticOperation): void {
  const optimistic = { ...state.optimistic };
  if (operation) optimistic[id] = operation; else delete optimistic[id];
  state = { ...state, optimistic };
  emit();
}

export function setUi(key: string, value: unknown): void {
  state = { ...state, ui: { ...state.ui, [key]: value } };
  emit();
}

function emit(): void { listeners.forEach((listener) => listener()); }
