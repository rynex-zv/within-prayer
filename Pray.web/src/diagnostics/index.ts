// Starts and stops diagnostic reporting with the person's choice. Off: nothing is installed (no listeners, no
// observers, no timers, no network). On: a handful of cheap listeners; every handler swallows its own errors.
import { takeNativeCrashReports } from "@/client/telemetry";
import { checkHealth, getDiagnosticsState, setNativeHardware, setNativeVersion, submitCrash, submitPerformance, subscribeDiagnostics, type CrashDetail } from "./reporter";
import { fingerprintOf, scrubStack, scrubText } from "./scrub";
import { addTrail, clearTrail, currentTrail, loadTrail, previousTrail, saveTrailNow } from "./trail";
import { BurstCounter, CALL_STORM_PER_METHOD, CALL_STORM_TOTAL, FREEZE_MS, REQUEST_STORM_PER_ADDRESS, SLOW_START_MS, WINDOW_MS, checkCallTiming, requestAddress, type PerformanceIssue } from "./watchdogRules";

type RouteSubscriber = (onRoute: (path: string) => void) => () => void;

const HEALTH_DELAY_MS = 15_000;
let installed: (() => void) | undefined;
let subscribeRoute: RouteSubscriber | undefined;
let currentRoute = "/";
let started = false;
let reporting = false; // re-entry guard: an error while reporting is never reported

/** Called once after the first render. `bootMs` = time from opening the page to the first screen. */
export function startDiagnostics(options: { subscribeRoute: RouteSubscriber; bootMs?: number }): void {
  if (started) return;
  started = true;
  subscribeRoute = options.subscribeRoute;
  subscribeDiagnostics(() => {
    const { consent } = getDiagnosticsState();
    if (consent && !installed) install();
    if (!consent && installed) uninstall();
  });
  if (!getDiagnosticsState().consent) return;
  install();
  if (options.bootMs !== undefined && options.bootMs >= SLOW_START_MS) {
    reportPerformance({ issue: "slow-start", subject: "startup", measuredMs: Math.round(options.bootMs), thresholdMs: SLOW_START_MS });
  }
}

/** For the React error page: a crash the person saw. */
export function reportRenderCrash(error: unknown): void {
  reportError(error, "error-boundary", true);
}

function install(): void {
  try {
    loadTrail();
    addTrail("app", "start");
    const disposers: (() => void)[] = [];
    const on = <K extends keyof WindowEventMap>(type: K, handler: (event: WindowEventMap[K]) => void, options?: AddEventListenerOptions) => {
      const safe = (event: WindowEventMap[K]) => { try { handler(event); } catch { /* never break the page */ } };
      window.addEventListener(type, safe, options);
      disposers.push(() => window.removeEventListener(type, safe, options));
    };

    on("error", (event) => reportError(event.error ?? event.message, "onerror", false));
    on("unhandledrejection", (event) => reportError(event.reason, "unhandledrejection", false));
    on("click", (event) => {
      const target = event.target instanceof Element ? event.target.closest("[data-selector-name]") : null;
      const name = target?.getAttribute("data-selector-name");
      if (name) addTrail("tap", name);
    }, { capture: true, passive: true });
    on("online", () => addTrail("app", "online"));
    on("offline", () => addTrail("app", "offline"));
    const onVisibility = () => {
      try {
        addTrail("app", document.visibilityState === "hidden" ? "hidden" : "visible");
        if (document.visibilityState === "hidden") saveTrailNow();
      } catch { /* ignore */ }
    };
    document.addEventListener("visibilitychange", onVisibility);
    disposers.push(() => document.removeEventListener("visibilitychange", onVisibility));

    // Program calls: the bridge already announces each finished call; only numbers are kept here.
    const calls = new BurstCounter(CALL_STORM_PER_METHOD, CALL_STORM_TOTAL);
    on("pray:rpc-timing" as keyof WindowEventMap, (event) => {
      const detail = (event as CustomEvent<{ event?: string; method?: string; elapsedMs?: number; errorCode?: string }>).detail;
      if (!detail?.method || (detail.event !== "success" && detail.event !== "failure" && detail.event !== "error")) return;
      const ok = detail.event === "success";
      const elapsed = typeof detail.elapsedMs === "number" ? detail.elapsedMs : 0;
      if (!detail.method.startsWith("mauiWebber.trace") && !detail.method.startsWith("diagnostics.")) addTrail("call", detail.method, { ok, ms: elapsed });
      const slow = checkCallTiming(detail.method, elapsed, detail.errorCode);
      if (slow) reportPerformance(slow);
      const burst = calls.hit(detail.method, Date.now());
      if (burst) reportPerformance({ issue: "call-storm", subject: burst.key, measuredMs: WINDOW_MS, thresholdMs: WINDOW_MS, count: burst.count, limit: burst.limit });
    });

    disposers.push(observeNetworkAndFreezes());

    if (subscribeRoute) {
      disposers.push(subscribeRoute((path) => {
        currentRoute = routeOnly(path);
        addTrail("route", currentRoute);
      }));
    }

    const healthTimer = setTimeout(() => {
      void checkHealth().then(collectNativeCrashes).catch(() => undefined);
    }, HEALTH_DELAY_MS);
    disposers.push(() => clearTimeout(healthTimer));

    installed = () => disposers.forEach((dispose) => { try { dispose(); } catch { /* ignore */ } });
  } catch {
    installed = () => undefined;
  }
}

function uninstall(): void {
  installed?.();
  installed = undefined;
  clearTrail();
}

function observeNetworkAndFreezes(): () => void {
  if (typeof PerformanceObserver === "undefined") return () => undefined;
  const supported = PerformanceObserver.supportedEntryTypes ?? [];
  const observers: PerformanceObserver[] = [];
  const requests = new BurstCounter(REQUEST_STORM_PER_ADDRESS);
  try {
    if (supported.includes("resource")) {
      const observer = new PerformanceObserver((list) => {
        try {
          const now = Date.now();
          for (const entry of list.getEntries()) {
            const address = requestAddress(entry.name);
            // Our own reports are excluded, so a broken API cannot look like a storm we then report.
            if (!address || address.includes("/api/within-prayer/reports/")) continue;
            const burst = requests.hit(address, now);
            if (burst) reportPerformance({ issue: "request-storm", subject: burst.key, measuredMs: WINDOW_MS, thresholdMs: WINDOW_MS, count: burst.count, limit: burst.limit });
          }
        } catch { /* ignore */ }
      });
      observer.observe({ type: "resource", buffered: false });
      observers.push(observer);
    }
    if (supported.includes("longtask")) {
      const observer = new PerformanceObserver((list) => {
        try {
          for (const entry of list.getEntries()) {
            if (entry.duration >= FREEZE_MS) reportPerformance({ issue: "freeze", subject: currentRoute, measuredMs: Math.round(entry.duration), thresholdMs: FREEZE_MS });
          }
        } catch { /* ignore */ }
      });
      observer.observe({ type: "longtask", buffered: false });
      observers.push(observer);
    }
  } catch {
    // Older WebViews: no observers, no network or freeze reports.
  }
  return () => observers.forEach((observer) => observer.disconnect());
}

const reportedPerformance = new Set<string>();

function reportPerformance(issue: PerformanceIssue): void {
  if (reporting) return;
  const key = `${issue.issue}|${issue.subject}`;
  if (reportedPerformance.has(key)) return;
  reportedPerformance.add(key);
  reporting = true;
  try {
    const subject = issue.issue === "request-storm" ? scrubText(issue.subject, 160) : issue.subject.slice(0, 120);
    submitPerformance({ ...issue, subject }, fingerprintOf("performance", issue.issue, subject), currentRoute, currentTrail(Date.now()));
  } catch {
    // ignore
  } finally {
    reporting = false;
  }
}

function reportError(error: unknown, mechanism: string, fatal: boolean): void {
  if (reporting || !installed) return;
  reporting = true;
  try {
    const crash = describe(error, "web", mechanism, fatal);
    // Errors from extensions or other origins carry nothing useful ("Script error.").
    if (!crash.message && crash.stack.length === 0) return;
    if (crash.message === "Script error." && crash.stack.length === 0) return;
    submitCrash(crash, fingerprintOf("web", crash.type, crash.message, crash.stack[0] ?? ""), currentRoute, currentTrail(Date.now()));
    saveTrailNow();
  } catch {
    // ignore
  } finally {
    reporting = false;
  }
}

async function collectNativeCrashes(): Promise<void> {
  try {
    const batch = await takeNativeCrashReports();
    setNativeVersion(batch.appVersion);
    setNativeHardware(batch.device);
    for (const file of (batch.crashes ?? []).slice(0, 3)) {
      const at = Date.parse(file.at ?? "") || Date.now();
      if (Date.now() - at > 7 * 24 * 60 * 60 * 1000) continue; // too old to help
      const crash: CrashDetail = {
        source: "native",
        fatal: file.mechanism !== "TaskScheduler.UnobservedTaskException",
        mechanism: scrubText(file.mechanism, 60) || "native",
        type: scrubText(file.type, 120) || "Exception",
        message: scrubText(file.message),
        stack: scrubStack(file.stack),
      };
      const nativeFrame = crash.stack.find((line) => line.startsWith("at ")) ?? "";
      submitCrash(crash, fingerprintOf("native", crash.type, crash.message, nativeFrame), "", previousTrail(at), at);
    }
  } catch {
    // ignore
  }
}

function describe(error: unknown, source: "web" | "native", mechanism: string, fatal: boolean): CrashDetail {
  if (error instanceof Error) {
    const stack = scrubStack(error.stack).filter((line) => !line.startsWith(`${error.name}:`) && line !== error.name);
    return { source, fatal, mechanism, type: scrubText(error.name, 120) || "Error", message: scrubText(error.message), stack };
  }
  return { source, fatal, mechanism, type: typeof error, message: scrubText(typeof error === "string" ? error : safeString(error)), stack: [] };
}

// A rejected value that is not an Error can be any data the code held: only its kind is kept.
function safeString(value: unknown): string {
  if (value === null || value === undefined) return String(value);
  if (typeof value === "object") return `[${(value as object).constructor?.name ?? "object"}]`;
  return typeof value === "number" || typeof value === "boolean" ? String(value) : `[${typeof value}]`;
}

function routeOnly(path: string): string {
  return (path || "/").split(/[?#]/, 1)[0].slice(0, 120) || "/";
}
