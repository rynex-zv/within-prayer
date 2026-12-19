import { createFileRoute } from "@tanstack/react-router";
import { AppLink } from "@/components/AppLink";
import { useEffect, useState } from "react";
import { Card } from "@/components/Card";
import { SettingsHeader } from "@/components/SettingsHeader";
import { DiagnosticReportsSetting } from "@/components/DiagnosticReportsSetting";
import { ToggleSetting } from "@/components/SettingsFormControls";
import { executeCommand, nativeBackendReady, platformIntents } from "@/client/applicationClient";
import { Mail, Globe, Bug, DownloadCloud, ShieldCheck, ChevronDown } from "lucide-react";
import { usePageLog } from "@/hooks/usePageLog";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useProjection } from "@/hooks/useProjection";
import { formatWebVersionLabel, resolveAppAssetUrl, useWebVersion } from "@/hooks/useWebVersion";
import { useWebUpdate } from "@/hooks/useWebUpdate";
import { useAppStore } from "@/state/appStore";
import { canReloadLegacyWindowsUpdate, legacyWindowsReloadUrl } from "@/native/legacyWindowsUpdate";
import { chosenSource, ownSiteUrl, saveChosenSource } from "@/browserSource";

type RemoteUrlState = { url?: string; isCustom?: boolean; keepAfterAppUpdate?: boolean };

export const Route = createFileRoute("/settings/about")({
  component: AboutPage,
});

function AboutPage() {
  usePageLog("settings.about");
  const t = useAppLabels();
  const { data: info } = useProjection<AboutSnapshot>("settings.getSnapshot", { section: "about" });
  const [pullStatus, setPullStatus] = useState("");
  const [isPullingRemote, setIsPullingRemote] = useState(false);
  // In a browser the website's own updater (loader.ts) follows the address: another website's build runs here, at
  // this site's address, so every setting and record stays. The apps keep their own setting (mauiWebber).
  const [inBrowser] = useState(() => !nativeBackendReady() && !!window.__prayWebUpdate);
  const [remoteUrl, setRemoteUrl] = useState(() => inBrowser ? chosenSource() || ownSiteUrl() : "");
  // Apps only: a web interface from a custom address can be kept when the app updates (otherwise the app's own wins).
  const [customWeb, setCustomWeb] = useState({ isCustom: false, keepAfterAppUpdate: false });
  const webVersion = useWebVersion();
  const webUpdate = useWebUpdate();
  const bridgeReady = useAppStore((state) => state.fieldSync["shell.bootstrap"]?.status !== "error");
  const lastSync = useAppStore((state) => state.fieldSync["theme.language"]?.status ?? "clean");
  const [downloadState, setDownloadState] = useState<DownloadState>({ status: "loading", platform: detectDevicePlatform() });
  // Installed from Google Play: updates come from Play, not from the APK on the website.
  const [storeUpdate, setStoreUpdate] = useState<StoreUpdateState | null>(null);

  useEffect(() => {
    console.info("[pray.about] mounted");
    if (inBrowser) return;
    void executeCommand<RemoteUrlState>("mauiWebber.getRemoteUrl").then((res) => {
      console.info("[pray.about] getRemoteUrl result", res);
      if (res.ok && res.data.url) {
        setRemoteUrl(res.data.url);
      }
      if (res.ok) setCustomWeb({ isCustom: res.data.isCustom === true, keepAfterAppUpdate: res.data.keepAfterAppUpdate === true });
    });
  }, []);

  useEffect(() => {
    if (!inBrowser && info?.remoteWebUrl) {
      setRemoteUrl(info.remoteWebUrl);
    }
  }, [info?.remoteWebUrl]);

  useEffect(() => {
    if (!info) return;
    let cancelled = false;
    void (async () => {
      // An older app does not know appUpdate.getStoreStatus: the answer is then an error and the APK is offered.
      const store = nativeBackendReady() ? await executeCommand<StoreUpdateState>("appUpdate.getStoreStatus") : null;
      if (cancelled) return;
      // A store copy is updated by its store only (Play, AppGallery, Amazon, ...): never the website APK.
      if (store?.ok && store.data?.source && store.data.source !== "none") { setStoreUpdate(store.data); return; }
      const download = await loadDeviceDownload(info.defaultRemoteWebUrl);
      if (!cancelled) setDownloadState(download);
    })();
    return () => { cancelled = true; };
  }, [info]);

  const saveRemoteUrl = async (url: string) => {
    console.info("[pray.about] saveRemoteUrl start", { url });
    setPullStatus(t("savingRemoteWebUrl"));
    if (inBrowser) {
      const saved = saveChosenSource(url);
      if (!saved) {
        setPullStatus(t("invalidRemoteWebUrl"));
        return false;
      }
      setRemoteUrl(saved);
      setPullStatus(`${t("remoteWebUrlSaved")}: ${saved}`);
      void window.__prayWebUpdate?.checkNow().catch(() => undefined);
      return true;
    }
    const res = await executeCommand<RemoteUrlState>("mauiWebber.setRemoteUrl", { url });
    console.info("[pray.about] saveRemoteUrl result", res);
    if (!res.ok) {
      setPullStatus(res.error || t("invalidRemoteWebUrl"));
      return false;
    }

    setRemoteUrl(res.data.url ?? url);
    setCustomWeb({ isCustom: res.data.isCustom === true, keepAfterAppUpdate: res.data.keepAfterAppUpdate === true });
    setPullStatus(`${t("remoteWebUrlSaved")}: ${res.data.url ?? url}`);
    return true;
  };

  const setKeepAfterAppUpdate = async (keep: boolean) => {
    const res = await executeCommand<RemoteUrlState>("mauiWebber.setKeepAfterAppUpdate", { keep });
    if (res.ok) setCustomWeb({ isCustom: res.data.isCustom === true, keepAfterAppUpdate: res.data.keepAfterAppUpdate === true });
  };

  const pullRemote = async () => {
    if (isPullingRemote) return;
    console.info("[pray.about] pullRemote start", { remoteUrl });
    setIsPullingRemote(true);
    try {
      setPullStatus(t("pullingLatestWebVersion"));
      const saved = await saveRemoteUrl(remoteUrl);
      console.info("[pray.about] pullRemote saved", { saved });
      if (!saved) {
        return;
      }
      if (inBrowser) {
        await pullInBrowser();
        return;
      }

      console.info("[pray.about] pullRemote callNative start");
      const res = await withTimeout(executeCommand<{
        status?: string;
        version?: string;
        lastPulledVersion?: string;
        url?: string;
        error?: string;
      }>("mauiWebber.pullRemote"), 45000, `${t("webUpdateFailed")} ${t("lastPulledVersion")}: ${t("unknown")}`);
      console.info("[pray.about] pullRemote callNative result", res);
      const data = "data" in res ? res.data : undefined;
      const version = data?.lastPulledVersion ?? data?.version ?? t("unknown");
      if (!res.ok) {
        const bundledVersion = document.querySelector<HTMLMetaElement>('meta[name="pray-web-version"]')?.content ?? "";
        if (canReloadLegacyWindowsUpdate(res.error, location.hostname, bundledVersion)) {
          location.replace(legacyWindowsReloadUrl(location.href));
          return;
        }
        setPullStatus(`${res.error || t("webUpdateFailed")} ${t("lastPulledVersion")}: ${version}`);
        return;
      }

      if (data?.status === "notAvailable") {
        setPullStatus(data.error ?? t("webUpdateFailed"));
        return;
      }
      if (data?.status === "same") {
        setPullStatus(`${t("sameVersion")} ${t("lastPulledVersion")}: ${version}`);
        return;
      }

      setPullStatus(`${t("pulledLatestWebVersion")} ${t("lastPulledVersion")}: ${version}`);
    } catch (error) {
      console.error("[pray.about] pullRemote error", error);
      setPullStatus(error instanceof Error ? error.message : `${t("webUpdateFailed")} ${t("lastPulledVersion")}: ${t("unknown")}`);
    } finally {
      console.info("[pray.about] pullRemote end");
      setIsPullingRemote(false);
    }
  };

  // Check the chosen website now and switch to its build when it is an update (as the apps' Pull does).
  const pullInBrowser = async () => {
    const api = window.__prayWebUpdate;
    if (!api) return;
    await api.checkNow();
    const result = api.getSnapshot();
    if (result.status === "ready") {
      setPullStatus(`${t("pulledLatestWebVersion")} ${t("lastPulledVersion")}: ${result.availableVersion}`);
      await api.apply();
      return;
    }
    if (result.status === "error") {
      setPullStatus(`${result.error || t("webUpdateFailed")}`);
      return;
    }
    setPullStatus(`${t("sameVersion")} ${t("lastPulledVersion")}: ${result.latestVersion || result.currentVersion || t("unknown")}`);
  };

  const applyWebUpdate = async () => {
    try {
      await webUpdate.apply();
    } catch (error) {
      setPullStatus(error instanceof Error ? error.message : t("webUpdateFailed"));
    }
  };

  if (!info) return <div className="h-40 animate-pulse rounded-xl bg-muted" />;

  return (
    <div>
      <SettingsHeader title={t("about")} />
      <div className="flex flex-col gap-3">
        <Card className="text-center">
          <div className="text-2xl font-bold" dir="auto">{t("AppTitle")}</div>
          <p className="mt-1 text-sm text-muted-foreground">{info.tagline}</p>
          {webVersion ? <p className="mt-2 text-xs text-muted-foreground" data-selector-name="about:web-version" dir="ltr">{formatWebVersionLabel(t, webVersion)}</p> : null}
          {webUpdate.status === "ready" || webUpdate.status === "applying" || (webUpdate.status === "error" && webUpdate.availableVersion) ? (
            <button
              type="button"
              onClick={() => void applyWebUpdate()}
              disabled={webUpdate.status === "applying"}
              data-selector-name="about:web-update"
              className="mx-auto mt-3 flex items-center justify-center gap-2 rounded-md bg-primary px-3 py-2 text-sm font-semibold text-primary-foreground disabled:opacity-60"
            >
              <DownloadCloud className="h-4 w-4" />
              {webUpdate.status === "applying"
                ? t("webUpdateApplying")
                : t("webUpdateButton").replace("{0}", webUpdate.availableVersion || webUpdate.latestVersion)}
            </button>
          ) : null}
          {webUpdate.error ? <p role="status" data-selector-name="about:web-update-error" className="mt-2 text-sm text-destructive">{t('webUpdateFailed')}</p> : null}
        </Card>
        <Card className="space-y-2 text-sm">
          <AppLink to="/settings/privacy" data-selector-name="about:privacy" className="flex min-h-11 items-center justify-center gap-2 rounded-md border border-border px-3 py-2 font-semibold text-foreground">
            <ShieldCheck aria-hidden="true" className="h-4 w-4" />
            {t("privacyPolicy")}
          </AppLink>
          <button type="button" onClick={() => platformIntents.openUrl("https://github.com/rynex-zv/within-prayer")} data-selector-name="about:source" className="flex min-h-11 w-full items-center justify-center gap-2 rounded-md border border-border px-3 py-2 font-semibold text-foreground">
            <Globe aria-hidden="true" className="h-4 w-4" />
            {info.source}
          </button>
          <AppLink to="/settings/credits" data-selector-name="about:third-party-credits" className="mt-2 block rounded-md border border-border px-3 py-3 text-center font-medium text-foreground">{t("thirdPartyCredits")}</AppLink>
          <p className="text-muted-foreground">{t("maintainedBy")} <span className="font-medium text-foreground">{info.maintainer}</span></p>
        </Card>
        <Card className="space-y-2">
          <div className="text-sm font-semibold">{t("diagnosticReports")}</div>
          <DiagnosticReportsSetting selectorPrefix="about" />
        </Card>
        <Card className="space-y-2">
          <div className="text-sm font-semibold">{info.contact}</div>
          <div className="space-y-1 text-sm">
            <div className="flex items-center gap-2"><Mail className="h-4 w-4 text-primary" /><bdi dir="ltr">{info.email}</bdi></div>
            <div className="flex items-center gap-2"><Globe className="h-4 w-4 text-primary" /><bdi dir="ltr">{info.website}</bdi></div>
            <p className="text-xs text-muted-foreground">{info.websiteNote}</p>
          </div>
        </Card>
        <div className="grid grid-cols-2 gap-2">
          <button onClick={() => platformIntents.openEmail(info.email)} className="flex items-center justify-center gap-2 rounded-md bg-primary px-3 py-2 text-sm font-medium text-primary-foreground"><Mail className="h-4 w-4" /> {t("emailRynex")}</button>
          <button onClick={() => platformIntents.openUrl(info.website)} className="flex items-center justify-center gap-2 rounded-md bg-secondary px-3 py-2 text-sm font-medium"><Globe className="h-4 w-4" /> {t("openWebsite")}</button>
          <button onClick={() => platformIntents.reportIssue()} className="flex items-center justify-center gap-2 rounded-md bg-secondary px-3 py-2 text-sm font-medium"><Bug className="h-4 w-4" /> {t("report")}</button>
          {storeUpdate ? <StoreUpdateControl state={storeUpdate} label={t} /> : <DownloadControl state={downloadState} label={t} />}
        </div>
        {/* Maintenance and developer tools stay out of sight until asked for: most people never need them. */}
        <details className="group rounded-xl border border-border bg-card" data-selector-name="about:advanced">
          <summary className="flex min-h-11 cursor-pointer list-none items-center justify-between gap-2 px-4 py-3 text-sm font-semibold" data-selector-name="about:advanced-toggle">
            {t("advanced")}
            <ChevronDown aria-hidden="true" className="h-4 w-4 text-muted-foreground transition-transform group-open:rotate-180" />
          </summary>
          <div className="flex flex-col gap-3 border-t border-border p-4">
        <p className="text-xs text-muted-foreground">{t("advancedHint")}</p>
        {nativeBackendReady() || inBrowser ? <button onClick={pullRemote} disabled={isPullingRemote} data-selector-name="about:pull-remote-web" className="flex items-center justify-center gap-2 rounded-md border border-border bg-card px-3 py-2 text-sm font-medium disabled:opacity-60"><DownloadCloud className="h-4 w-4" /> {isPullingRemote ? t("pulling") : t("pullLatestWebVersion")}</button> : null}
        <div className="grid gap-2">
          <label className="text-xs font-medium text-muted-foreground" htmlFor="remote-web-url">{t("remoteWebBundleUrl")}</label>
          <div className="grid grid-cols-[minmax(0,1fr)_auto] gap-2">
            <input
              id="remote-web-url"
              dir="ltr"
              value={remoteUrl}
              onChange={(event) => setRemoteUrl(event.currentTarget.value)}
              data-selector-name="about:remote-web-url"
              className="w-full min-w-0 min-h-10 rounded-md border border-input bg-card px-3 py-2 text-sm"
              inputMode="url"
              spellCheck={false}
            />
            <button
              type="button"
              onClick={() => void saveRemoteUrl(remoteUrl)}
              data-selector-name="about:save-remote-web-url"
              className="rounded-md border border-border bg-card px-3 py-2 text-sm font-medium"
            >
              {t("save")}
            </button>
          </div>
          <button
            type="button"
            onClick={() => void saveRemoteUrl(inBrowser ? ownSiteUrl() : info.defaultRemoteWebUrl)}
            data-selector-name="about:reset-remote-web-url"
            className="justify-self-start rounded-md bg-secondary px-3 py-2 text-xs font-medium"
          >
            {t("resetToDefault")}
          </button>
          {nativeBackendReady() && customWeb.isCustom ? (
            <div className="grid gap-1">
              <ToggleSetting
                label={t("keepCustomWebAfterUpdate")}
                checked={customWeb.keepAfterAppUpdate}
                onChange={(keep) => void setKeepAfterAppUpdate(keep)}
                selectorName="about:keep-custom-web"
                onLabel={t("enabled")}
                offLabel={t("disabled")}
              />
              <p className="text-xs text-muted-foreground">{t("keepCustomWebAfterUpdateHint")}</p>
            </div>
          ) : null}
        </div>
        {pullStatus ? <div data-selector-name="about:pull-remote-status" className="text-center text-xs text-muted-foreground">{pullStatus}</div> : null}
        <div className="rounded-md border border-border p-3" data-selector-name="about:diagnostics">
          <div className="text-sm font-semibold">{t("diagnostics")}</div>
          <div className="mt-2 space-y-1 text-xs text-muted-foreground">
            <div>{t("bridgeReady")}: <span className="font-medium text-foreground" dir="ltr">{String(bridgeReady)}</span></div>
            <div>{t("lastSync")}: <span className="font-medium text-foreground" dir="ltr">{lastSync}</span></div>
          </div>
        </div>
          </div>
        </details>
      </div>
    </div>
  );
}

type AboutSnapshot = {
  tagline: string;
  source: string;
  maintainer: string;
  contact: string;
  email: string;
  website: string;
  websiteNote: string;
  remoteWebUrl: string;
  defaultRemoteWebUrl: string;
};

type AppDownload = {
  platform: "windows" | "android" | "ios" | "desktop";
  kind: "exe" | "zip" | "apk" | "ios";
  url: string;
  label: string;
  version?: string;
};

type DevicePlatform = "windows" | "android" | "ios" | "desktop";

type DownloadState =
  | { status: "loading"; platform: DevicePlatform }
  | { status: "ready"; platform: DevicePlatform; download: AppDownload }
  | { status: "up-to-date"; platform: DevicePlatform; download: AppDownload }
  | { status: "unavailable" | "error"; platform: DevicePlatform };

type StoreSource = "appgallery" | "amazon" | "honor" | "galaxy" | "fdroid";

/** Store names are brand names: the same in every language. */
const storeNames: Record<StoreSource, string> = {
  appgallery: "Huawei AppGallery",
  amazon: "Amazon Appstore",
  honor: "HONOR App Market",
  galaxy: "Galaxy Store",
  fdroid: "F-Droid",
};

/** A Latin store name inside Arabic text keeps its own direction (first-strong isolate). */
const isolate = (text: string) => `\u2068${text}\u2069`;

type StoreUpdateState = {
  source: "play" | StoreSource | "none";
  checkedOk?: boolean;
  available?: boolean;
  installedVersionCode?: number;
  availableVersionCode?: number;
  inAppUpdate?: boolean;
};

/** Installed from a store. Google Play: what Play says, and a button that opens the Play update screen (or the Play page). */
function StoreUpdateControl({ state, label }: { state: StoreUpdateState; label: (key: string) => string }) {
  const [opening, setOpening] = useState(false);
  const open = async () => {
    setOpening(true);
    try { await executeCommand("appUpdate.openStore"); } finally { setOpening(false); }
  };
  if (state.source !== "play" && state.source !== "none") {
    // Other stores cannot be asked for the newest version without their own SDK: point at the app's store page.
    // A store this page does not know yet (a newer app) is still named, by its id.
    const store = isolate(storeNames[state.source] ?? String(state.source));
    return (
      <div className="col-span-2 flex flex-col gap-2" data-selector-name="about:store-update">
        <div data-selector-name="about:store-update-status" className="rounded-md border border-border bg-card px-3 py-2 text-center text-sm text-muted-foreground">{label("storeUpdates").replace("{0}", store)}</div>
        <button
          type="button"
          onClick={() => void open()}
          disabled={opening}
          data-selector-name="about:store-update-open"
          className="flex items-center justify-center gap-2 rounded-md bg-secondary px-3 py-2 text-sm font-medium disabled:opacity-60"
        >
          <DownloadCloud className="h-4 w-4" /> {label("storeOpenPage").replace("{0}", store)}
        </button>
      </div>
    );
  }
  const status = !state.checkedOk ? label("playUpdateUnknown")
    : state.available ? label("playUpdateAvailable")
    : label("playUpToDate");
  return (
    <div className="col-span-2 flex flex-col gap-2" data-selector-name="about:play-update">
      <div data-selector-name="about:play-update-status" className="rounded-md border border-border bg-card px-3 py-2 text-center text-sm text-muted-foreground">{status}</div>
      <button
        type="button"
        onClick={() => void open()}
        disabled={opening}
        data-selector-name="about:play-update-open"
        className={state.available
          ? "flex items-center justify-center gap-2 rounded-md bg-primary px-3 py-2 text-sm font-medium text-primary-foreground disabled:opacity-60"
          : "flex items-center justify-center gap-2 rounded-md bg-secondary px-3 py-2 text-sm font-medium disabled:opacity-60"}
      >
        <DownloadCloud className="h-4 w-4" /> {state.available ? label("playUpdateButton") : label("playOpenPage")}
      </button>
    </div>
  );
}

/** A download without a hoverable link: a detached anchor clicked once, never shown. */
function startDownload(url: string) {
  const anchor = document.createElement("a");
  anchor.href = url;
  anchor.download = "";
  anchor.click();
}

function DownloadControl({ state, label }: { state: DownloadState; label: (key: string) => string }) {
  if (state.status === "ready") {
    return <button type="button" onClick={() => startDownload(state.download.url)} data-selector-name="about:download-native-app" className="col-span-2 flex items-center justify-center gap-2 rounded-md bg-primary px-3 py-2 text-sm font-medium text-primary-foreground"><DownloadCloud className="h-4 w-4" /> {downloadLabel(state.download, label)}</button>;
  }

  if (state.status === "up-to-date") {
    return <div data-selector-name="about:download-native-app-status" className="col-span-2 rounded-md border border-border bg-card px-3 py-2 text-center text-sm text-muted-foreground">{label("sameVersion")} ({state.download.version ?? platformLabel(state.platform)})</div>;
  }

  return (
    <div data-selector-name="about:download-native-app-status" className="col-span-2 rounded-md border border-border bg-card px-3 py-2 text-center text-sm text-muted-foreground">
      {state.status === "loading" ? label("checkingDeviceDownload") : `${label("downloadUnavailableForDevice")} (${platformLabel(state.platform)})`}
    </div>
  );
}

async function loadDeviceDownload(remoteBaseUrl: string): Promise<DownloadState> {
  const platform = detectDevicePlatform();
  if (typeof navigator === "undefined") return { status: "unavailable", platform };
  try {
    const manifestUrl = resolveLiveDownloadManifestUrl(remoteBaseUrl);
    const response = await fetch(manifestUrl, { cache: "no-store" });
    if (!response.ok) return { status: "error", platform };
    if (!response.headers.get("content-type")?.toLowerCase().includes("json")) return { status: "error", platform };
    const manifest = await response.json() as { files?: AppDownload[] };
    const candidates = (manifest.files ?? []).filter((file) => matchesDevice(file, platform)).map((file) => ({
      ...file,
      url: new URL(file.url, manifestUrl).toString(),
    }));
    for (const candidate of sortDownloads(candidates)) {
      if (await urlExists(candidate.url)) {
        return { status: "ready", platform, download: candidate };
      }
    }
  } catch {
    return { status: "error", platform };
  }
  return { status: "unavailable", platform };
}

function resolveLiveDownloadManifestUrl(remoteBaseUrl: string): string {
  const baseUrl = nativeBackendReady()
    ? new URL("downloads/manifest.json", ensureTrailingSlash(remoteBaseUrl))
    : new URL(resolveAppAssetUrl("downloads/manifest.json"), document.baseURI);
  baseUrl.searchParams.set("native-download-check", String(Date.now()));
  return baseUrl.toString();
}

function ensureTrailingSlash(value: string): string {
  return value.endsWith("/") ? value : `${value}/`;
}

function detectDevicePlatform(): DevicePlatform {
  if (typeof navigator === "undefined") return "desktop";
  const userAgent = navigator.userAgent;
  if (/Android/i.test(userAgent)) return "android";
  if (/iPhone|iPad|iPod/i.test(userAgent)) return "ios";
  if (/Windows/i.test(userAgent)) return "windows";
  return "desktop";
}

function matchesDevice(file: AppDownload, platform: DevicePlatform): boolean {
  if (platform === "android") return file.kind === "apk" && file.platform === "android";
  if (platform === "ios") return file.kind === "ios" && file.platform === "ios";
  if (platform === "windows") return file.platform === "windows" && (file.kind === "exe" || file.kind === "zip");
  return file.platform === "desktop" && file.kind === "zip";
}

function platformLabel(platform: DevicePlatform): string {
  if (platform === "android") return "Android";
  if (platform === "ios") return "iOS";
  if (platform === "windows") return "Windows";
  return "Desktop";
}

function sortDownloads(files: AppDownload[]): AppDownload[] {
  const priority = new Map<AppDownload["kind"], number>([
    ["apk", 0],
    ["ios", 0],
    ["exe", 0],
    ["zip", 1],
  ]);
  return [...files].sort((a, b) => (priority.get(a.kind) ?? 9) - (priority.get(b.kind) ?? 9));
}

function downloadLabel(download: AppDownload, label: (key: string) => string): string {
  const name = download.kind === "apk" || download.platform === "android" ? label("downloadAndroidApk")
    : download.kind === "exe" ? label("downloadWindowsExe")
    : download.kind === "zip" ? label("downloadDesktopZip")
    : download.kind === "ios" || download.platform === "ios" ? label("downloadIosBuild")
    : download.label;
  const version = formatNativeDownloadVersion(download.version, label);
  return version ? `${name} — ${version}` : name;
}

function formatNativeDownloadVersion(version: string | undefined, label: (key: string) => string): string {
  const match = version?.match(/^\s*([0-9]+(?:\.[0-9]+){1,3})\s*\(\s*web\s*([0-9]+)\s*\)\s*$/i);
  if (!match) return version ?? "";
  return `${formatTemplate(label("nativeAppVersion"), match[1])} / ${formatTemplate(label("embeddedWebVersion"), match[2])}`;
}

function formatTemplate(template: string, value: string): string {
  return template && template !== "nativeAppVersion" && template !== "embeddedWebVersion"
    ? template.replace("{0}", value)
    : value;
}

async function urlExists(url: string): Promise<boolean> {
  try {
    const resolvedUrl = new URL(url, document.baseURI);
    resolvedUrl.searchParams.set("native-download-head", String(Date.now()));
    const response = await fetch(resolvedUrl, { method: "HEAD", cache: "no-store" });
    const contentType = response.headers.get("content-type")?.toLowerCase() ?? "";
    return response.ok && !contentType.includes("html") && !contentType.includes("json");
  } catch {
    return false;
  }
}

function withTimeout<T>(promise: Promise<T>, timeoutMs: number, error: string): Promise<T> {
  return new Promise((resolve, reject) => {
    const timeout = window.setTimeout(() => reject(new Error(error)), timeoutMs);
    promise.then(
      (value) => {
        window.clearTimeout(timeout);
        resolve(value);
      },
      (reason) => {
        window.clearTimeout(timeout);
        reject(reason);
      },
    );
  });
}
