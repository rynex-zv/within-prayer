import { createFileRoute } from "@tanstack/react-router";
import { useEffect, useState } from "react";
import { SettingsHeader } from "@/components/SettingsHeader";
import { SectionBlock, StatusLine } from "@/components/SettingsFormControls";
import type { AdhanSettings } from "@/domains/today/adhanSettings";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useProjection } from "@/hooks/useProjection";
import { nativeBackendReady, patchSettingsSection, platformIntents } from "@/client/applicationClient";
import { builtinAdhanBytes, BUNDLED_WEB_ADHAN, browserAdhanNeedsDownload, downloadBrowserAdhan, downloadedBrowserAdhans, removeBrowserAdhanDownload } from "@/native/browserAdhanSounds";

export const Route = createFileRoute("/settings/adhan")({
  component: AdhanPage,
});

function AdhanPage() {
  const t = useAppLabels();
  const { data, setData } = useProjection<AdhanSettings>("settings.getSnapshot", { section: "adhan" }, "settings.adhan");
  const [status, setStatus] = useState("ready");
  const [errorMessage, setErrorMessage] = useState("");
  const [playingSoundId, setPlayingSoundId] = useState<string | null>(null);
  // Web only: the app ships one adhan; the others are downloads kept in Cache Storage.
  const webDownloads = !nativeBackendReady();
  const [downloaded, setDownloaded] = useState<Set<string>>(new Set());
  const [downloading, setDownloading] = useState<string | null>(null);
  useEffect(() => {
    if (webDownloads) void downloadedBrowserAdhans().then(setDownloaded).catch(() => undefined);
  }, [webDownloads]);

  if (!data) return null;

  const patch = (next: AdhanSettings) => {
    setData(next);
    setStatus("saving");
    setErrorMessage("");
    void patchSettingsSection("adhan", next).then((response) => {
      if (!response.ok) {
        setErrorMessage(response.error ?? t("errorSomethingWentWrong"));
        return setStatus("error");
      }
      setData(response.data.projection);
      setStatus("saved");
    });
  };

  const applyProjectionResponse = (response: { ok: boolean; data?: unknown; error?: string }) => {
    if (!response.ok) {
      setErrorMessage(response.error ?? t("errorSomethingWentWrong"));
      setStatus("error");
      return;
    }

    const payload = response.data as (Partial<AdhanSettings> & { projection?: AdhanSettings; cancelled?: boolean }) | undefined;
    if (payload?.cancelled) {
      setStatus("ready");
      setErrorMessage("");
      return;
    }

    if (payload?.projection) {
      setData(payload.projection);
      setStatus("saved");
      setErrorMessage("");
      return;
    }

    // Native interactive operations return the confirmed Adhan projection
    // directly. Install it immediately as well as through the app event so a
    // completed file picker can never leave this screen visually stale.
    if (Array.isArray(payload?.sounds)) {
      setData(payload as AdhanSettings);
      setStatus("saved");
      setErrorMessage("");
      return;
    }

    setStatus("error");
  };

  const addCustomSound = async () => {
    setStatus("saving");
    setErrorMessage("");
    applyProjectionResponse(await platformIntents.addCustomAdhanSound());
  };

  const removeCustomSound = async (id: string) => {
    setStatus("saving");
    applyProjectionResponse(await platformIntents.removeCustomAdhanSound(id));
  };

  const previewSound = async (id: string) => {
    const stopping = playingSoundId === id;
    const response = stopping
      ? await platformIntents.stopAdhanSoundPreview()
      : await platformIntents.previewAdhanSound(id);
    if (!response.ok) setStatus("error");
    else setPlayingSoundId(stopping ? null : id);
  };

  // The browser keeps downloads in Cache Storage; the apps download into their own folder and report it per sound.
  type Sound = AdhanSettings["sounds"][number];
  const needsDownload = (sound: Sound) => webDownloads
    ? browserAdhanNeedsDownload(sound.id) && !downloaded.has(sound.id)
    : sound.needsDownload === true;
  const isDownloaded = (sound: Sound) => webDownloads ? downloaded.has(sound.id) : sound.isDownloaded === true;

  const downloadSound = async (id: string) => {
    setDownloading(id);
    setErrorMessage("");
    try {
      if (webDownloads) {
        await downloadBrowserAdhan(id);
        setDownloaded(await downloadedBrowserAdhans());
      } else {
        const response = await platformIntents.downloadAdhanSound(id);
        if (!response.ok) throw new Error(response.error);
        applyProjectionResponse(response);
      }
    } catch {
      setErrorMessage(t("adhanDownloadFailed"));
    } finally {
      setDownloading(null);
    }
  };

  const removeDownload = async (id: string) => {
    if (playingSoundId === id) await previewSound(id);
    if (webDownloads) {
      await removeBrowserAdhanDownload(id);
      setDownloaded(await downloadedBrowserAdhans());
    } else {
      applyProjectionResponse(await platformIntents.removeAdhanDownload(id));
    }
  };

  return (
    <div data-selector-name="adhan:page" className="flex flex-col gap-3">
      <SettingsHeader title={t("adhanSounds")} />
      {status !== "ready" ? <StatusLine selectorName="adhan:status" value={t(`status_${status}`)} /> : null}
      {errorMessage ? (
        <div role="alert" data-selector-name="adhan:error" className="rounded-md border border-destructive/30 bg-destructive/10 p-3 text-sm text-destructive">
          {errorMessage}
        </div>
      ) : null}

      <p className="text-sm text-muted-foreground" data-selector-name="adhan:intro">{t("adhanSoundsIntro")}</p>

      <SectionBlock title={t("adhanSound")}>
        <button
          type="button"
          onClick={() => void addCustomSound()}
          data-selector-name="adhan:add-custom-sound"
          className="rounded-md border border-border bg-card px-3 py-2 text-sm font-medium text-card-foreground"
        >
          {t("addCustomSound")}
			  </button>
        <div className="space-y-2">
          {webDownloads ? (
            <p className="text-xs text-muted-foreground" data-selector-name="adhan:web-downloads-hint">
              {t("adhanWebDownloadsHint").replaceAll("{0}", data.sounds.find((sound) => sound.id === BUNDLED_WEB_ADHAN)?.label ?? BUNDLED_WEB_ADHAN)}
            </p>
          ) : null}
          {data.sounds.map((sound) => (
            <div key={sound.id} className="grid grid-cols-[1fr_auto_auto_auto] items-center gap-2 rounded-md border border-border bg-background p-2 text-sm">
              <span>{sound.label}</span>
              {needsDownload(sound) ? (
                <button type="button" disabled={downloading !== null} onClick={() => void downloadSound(sound.id)} className="col-span-2 rounded-md border border-border px-2 py-1 text-xs disabled:opacity-40" data-selector-name={`adhan:sound-download:${sound.id}`}>
                  {downloading === sound.id ? t("adhanDownloading") : t("adhanDownload").replace("{0}", formatMegabytes(sound.downloadBytes || builtinAdhanBytes(sound.id)))}
                </button>
              ) : (
                <>
                  <button type="button" onClick={() => patch({ ...data, sounds: data.sounds.map((item) => ({ ...item, selected: item.id === sound.id })) })} className="rounded-md border border-border px-2 py-1 text-xs" data-selector-name={`adhan:sound-select:${sound.id}`}>
                    {sound.selected ? t("selected") : t("select")}
                  </button>
                  <button type="button" disabled={sound.canPreview === false} onClick={() => void previewSound(sound.id)} className="rounded-md border border-border px-2 py-1 text-xs disabled:opacity-40" data-selector-name={`adhan:sound-play:${sound.id}`}>
                    {playingSoundId === sound.id ? t("Stop") : t("play")}
                  </button>
                </>
              )}
              {sound.isCustom ? (
                <button type="button" onClick={() => void removeCustomSound(sound.id)} className="rounded-md border border-border px-2 py-1 text-xs" data-selector-name={`adhan:sound-remove:${sound.id}`}>
                  {t("remove")}
                </button>
              ) : isDownloaded(sound) ? (
                <button type="button" onClick={() => void removeDownload(sound.id)} className="rounded-md border border-border px-2 py-1 text-xs" data-selector-name={`adhan:sound-remove-download:${sound.id}`}>
                  {t("remove")}
                </button>
              ) : <span />}
            </div>
          ))}
        </div>
        <div className="text-sm text-card-foreground">
          <div className="mb-1 flex items-center justify-between text-xs text-muted-foreground">
            <span>{t("volume")}</span>
            <span data-selector-name="adhan:volume-label">{data.volume}%</span>
          </div>
          <input
            type="range"
            min="0"
            max="100"
            value={data.volume}
            onChange={(event) => patch({ ...data, volume: Number(event.currentTarget.value) || 0 })}
            aria-label={t("volume")}
            data-selector-name="adhan:volume"
            className="w-full accent-primary"
          />
        </div>
      </SectionBlock>

    </div>
  );
}

/** "7.2 MB", with the browser's number formatting for the current locale. */
function formatMegabytes(bytes: number | undefined): string {
  if (!bytes) return "";
  // First-strong isolates keep "7.2 MB" in order inside right-to-left labels.
  return `⁨${(bytes / 1_000_000).toLocaleString(document.documentElement.lang || undefined, { maximumFractionDigits: 1 })} MB⁩`;
}
