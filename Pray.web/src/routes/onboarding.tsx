import { permissionsToRequest } from "./onboardingPermissions";
import { cn } from "@/lib/utils";
import { createFileRoute, useNavigate } from "@tanstack/react-router";
import { setPageBack } from "@/lib/pageBack";
import { MANUAL_LOCATION_EDIT } from "@/lib/locationEdit";
import { useEffect, useRef, useState } from "react";
import { useFirstOrder } from "@/hooks/useFirstOrder";
import { useProjection } from "@/hooks/useProjection";
import { executeCommand, platformIntents, updateSettingsSection } from "@/client/applicationClient";
import { watchPermissionChanges } from "@/native/webPlatformAdapter";
import { Card } from "@/components/Card";
import { PlacePicker, type PickerPlace } from "@/components/PlacePicker";
import { CoordinateInput } from "@/components/CoordinateInput";
import { Field } from "@/components/Field";
import { AlertTriangle, ChevronLeft, ChevronRight } from "lucide-react";
import { PageLog } from "@/components/PageLog";
import { useAppLabels } from "@/hooks/useAppLabels";
import { confirmAppLocation, refreshAppLocation, refreshAutomaticLocation, setLanguage, setOnboardingCompleted, useAppStore } from "@/state/appStore";

export const Route = createFileRoute("/onboarding")({
  head: () => ({
    meta: [
      { name: "robots", content: "noindex" },
    ],
  }),
  component: OnboardingPage,
});

type Snapshot = {
  completed?: boolean; steps?: string[]; language: string;
  languages?: { code: string; name: string }[];
  permissionsScenario?: string; vpnWarning?: boolean;
  canUseInternet?: boolean; canUseGps?: boolean;
  title?: string; subtitle?: string;
  permissions?: PermissionItem[] | { items?: PermissionItem[]; alarmMode?: PermissionItem };
  location?: LocationSettings;
};

const LOCATION_STEP = 2;

type Country = { code: string; name: string; cities: string[] };
type Place = PickerPlace;
type PermissionItem = {
  id?: string;
  isGranted?: boolean;
  permissionState?: string;
  title?: string;
  name?: string;
  description?: string;
  status?: string;
  action?: string;
};
type LocationSettings = {
  useGps?: boolean;
  latitude?: number;
  longitude?: number;
  country?: string;
  countryName?: string;
  city?: string;
  placeId?: number | null;
  region?: string;
  timeZoneId?: string;
  vpnWarning?: boolean;
  countries?: Country[];
  places?: Place[];
};
type LocationConfirmation = { value: LocationSettings; calculated?: LocationSettings };

function OnboardingPage() {
  const t = useAppLabels();
  const { data, refresh, setData } = useProjection<Snapshot>("onboarding.getSnapshot");
  const [step, setStep] = useState(0);
  // The phone's back button goes to the previous step; on the first step it closes the app.
  useEffect(() => {
    setPageBack(() => {
      if (step === 0) return false;
      setStep(step - 1);
      return true;
    });
    return () => setPageBack(null);
  }, [step]);
  const [finishError, setFinishError] = useState("");
  // A message belongs to the step it came from: moving on (or back) starts clean.
  useEffect(() => { setFinishError(""); }, [step]);
  const [finishing, setFinishing] = useState(false);
  const [requestingPermission, setRequestingPermission] = useState<string | null>(null);
  const navigate = useNavigate();
  const language = useAppStore((state) => state.language);
  const languages = useAppStore((state) => state.languages);
  const direction = useAppStore((state) => state.direction);
  const autoLocationStep = useRef(false);
  const manualLocationRevision = useRef(0);
  useEffect(() => {
    if (data?.completed) {
      setOnboardingCompleted(true);
      void navigate({ to: "/", replace: true });
    }
  }, [data?.completed, navigate]);
  useEffect(() => watchPermissionChanges(() => { void refresh(true); }), [refresh]);
  useEffect(() => {
    if (!data || step !== 2) {
      autoLocationStep.current = false;
      return;
    }
    if (autoLocationStep.current) return;
    autoLocationStep.current = true;
    const revisionAtStart = manualLocationRevision.current;
    void refreshAutomaticLocation().then(() => {
      // A GPS/IP result that started before the user edited a location field
      // must never repaint the form over the confirmed manual value.
      if (manualLocationRevision.current === revisionAtStart) return refresh(true);
    });
  }, [data, refresh, step]);
  // Same order as the program sends with anything already granted at the end, decided when the list first shows.
  const permissionItems = useFirstOrder(
    Array.isArray(data?.permissions) ? data.permissions : (data?.permissions?.items ?? []),
    (permission) => permission.id ?? permission.title ?? permission.name ?? "",
    (x, y) => Number(x.isGranted === true) - Number(y.isGranted === true));
  if (!data) return null;

  const allSteps = data.steps?.length ? data.steps : [t("language"), t("permissions"), t("locationAndGps")];
  const locationVpnWarning = data.vpnWarning ?? data.location?.vpnWarning ?? false;
  const languageOptions = languages.length ? languages : (data.languages ?? []);
  const selectedLanguage = language || data.language || "en";
  const isPermissionGranted = (permission: PermissionItem) => permission.isGranted === true;
  // Only the OS state counts: a request that merely opened system settings has not granted anything.
  // Items the platform cannot grant (e.g. background alarms in a browser) are shown but not counted.
  const grantableItems = permissionItems.filter((permission) => permission.permissionState !== "unsupported");
  const permissionSummary = grantableItems.length
    ? `${grantableItems.filter(isPermissionGranted).length} / ${grantableItems.length}`
    : t("permissionStatus");
  const locationPermission = permissionItems.find((permission) => permission.id?.toLowerCase() === "location");
  const locationPermissionGranted = !!locationPermission && isPermissionGranted(locationPermission);
  const locationGpsReady = !!data.location?.useGps && hasUsableCoordinates(data.location.latitude, data.location.longitude);
  const locationAccessReady = locationPermissionGranted || locationGpsReady;
  // With location already granted the GPS answers the location question: the location step is not shown.
  // Someone already on that step (e.g. GPS gave no position) keeps it.
  const skipLocationStep = locationPermissionGranted && step < LOCATION_STEP && allSteps.length > LOCATION_STEP;
  const steps = skipLocationStep ? allSteps.slice(0, LOCATION_STEP) : allSteps;
  const cur = steps[step];
  const NextIcon = direction === "rtl" ? ChevronLeft : ChevronRight;
  const patchLocation = async (location: LocationSettings, resolveCoordinates = false) => {
    manualLocationRevision.current += 1;
    setData({ ...data, location });
    const response = await updateSettingsSection<LocationConfirmation, LocationSettings>("locations", location);
    if (!response.ok) {
      setFinishError(t("status_error"));
      return false;
    }

    const confirmed = response.data.calculated ?? location;
    setData({ ...data, location: confirmed });
    if (resolveCoordinates) {
      const resolved = await platformIntents.reverseGeocode<LocationSettings>(location.latitude!, location.longitude!);
      if (resolved.ok) {
        setData({ ...data, location: resolved.data });
      }
    }
    setFinishError("");
    return confirmed;
  };
  const refreshGpsFromNative = async () => {
    const response = await platformIntents.refreshLocation<LocationSettings | { location?: LocationSettings }>({ source: "gps" });
    if (!response.ok) {
      setFinishError(response.error);
      return false;
    }

    const location = (response.data as { location?: LocationSettings }).location ?? response.data as LocationSettings;
    if (!hasUsableCoordinates(location?.latitude, location?.longitude)) {
      setFinishError(t("onboardingLocationInvalid"));
      return false;
    }
    setData({ ...data, location });
    setFinishError("");
    return true;
  };
  const requestLocationPermission = async () => {
    if (requestingPermission) return false;
    setRequestingPermission("location");
    const permission = await platformIntents.requestPermission("location");
    const refreshed = permission.ok && await refreshAutomaticLocation({ force: true });
    if (refreshed) {
      await refresh(true);
    } else if (!permission.ok) {
      await refresh(true);
      if (permission.errorInfo.code !== "platform_timeout") setFinishError(permission.error);
    }
    setRequestingPermission(null);
    return refreshed;
  };
  const refreshGps = async () => {
    if (!locationAccessReady) {
      await requestLocationPermission();
      return;
    }

    await refreshGpsFromNative();
  };
  // A fresh GPS position, or undefined when the phone/browser gives none.
  const gpsLocation = async (): Promise<LocationSettings | undefined> => {
    const response = await platformIntents.refreshLocation<LocationSettings | { location?: LocationSettings }>({ source: "gps" });
    if (!response.ok) return undefined;
    const location = (response.data as { location?: LocationSettings }).location ?? response.data as LocationSettings;
    return hasUsableCoordinates(location?.latitude, location?.longitude) ? { ...location, useGps: true } : undefined;
  };
  // Saves the language and (when usable) the location, then marks onboarding done and opens Home.
  const finishOnboarding = async (location: LocationSettings | undefined, useGps: boolean, requireLocation: boolean) => {
    const usable = !!location && hasUsableCoordinates(location.latitude, location.longitude);
    if (requireLocation && !usable) {
      setFinishError(t("onboardingLocationInvalid"));
      return false;
    }

    // The visible default is a real user choice too. Persist it even when
    // the language button was never clicked, so old repository state cannot win.
    setFinishing(true);
    setFinishError("");
    if (!await setLanguage(selectedLanguage)) {
      setFinishError(t("status_error"));
      setFinishing(false);
      return false;
    }

    let confirmedLocation: LocationSettings | false | undefined;
    if (usable) {
      confirmedLocation = await patchLocation({ ...location!, useGps });
      if (!confirmedLocation) {
        setFinishing(false);
        return false;
      }
    }

    const completed = await executeCommand("onboarding.complete");
    if (!completed.ok) {
      setFinishError(completed.error || t("status_error"));
      setFinishing(false);
      return false;
    }

    setData({ ...data, completed: true });
    setOnboardingCompleted(true);
    if (confirmedLocation) await confirmAppLocation(confirmedLocation);
    await navigate({ to: "/", replace: true });
    return true;
  };
  const skipOnboarding = async () => {
    if (finishing) return;
    setFinishing(true);
    // Skipping still uses the GPS when it is allowed; otherwise whatever location the app already has.
    const location = (locationAccessReady ? await gpsLocation() : undefined) ?? data.location;
    const usable = !!location && hasUsableCoordinates(location.latitude, location.longitude);
    if (!await finishOnboarding(location, !!location?.useGps && locationAccessReady, false) || usable) return;
    // Skipped with no location at all: try the IP location (no permission needed). If that fails too, Today
    // asks for a location source instead of showing an error whose only button (calculation method) cannot fix it.
    if (!await refreshAppLocation("ip")) await confirmAppLocation({ latitude: Number.NaN, longitude: Number.NaN });
  };
  const places = data.location?.places ?? [];
  const currentCountry = data.location?.countries?.find((item) => item.code === data.location?.country);
  const choosePlace = (place: PickerPlace) => {
    if (!data.location) return;
    void patchLocation({ ...data.location, ...MANUAL_LOCATION_EDIT, country: place.countryCode, countryName: place.country,
      city: place.city, placeId: place.id ?? null, region: place.region ?? "", latitude: place.latitude,
      longitude: place.longitude, timeZoneId: place.timeZoneId });
  };
  return (
    <div className="flex h-[calc(100vh-7rem)] min-h-0 flex-col" dir={direction} data-selector-name="onboarding:page">
      <div className="mb-4 flex shrink-0 items-center gap-1" data-selector-name="onboarding:progress">
        {steps.map((_, i) => (
          <div key={i} data-selector-name={`onboarding:progress:${i}`} className={`h-1 flex-1 rounded-full ${i <= step ? "bg-primary" : "bg-muted"}`} />
        ))}
      </div>

      <Card className="min-h-0 flex-1 space-y-4 overflow-y-auto" data-selector-name="onboarding:card">
        <div className="flex items-center justify-between gap-2">
          <div className="text-xs uppercase tracking-wider text-muted-foreground" data-selector-name="onboarding:step-label">
            {t("stepProgress")} {step + 1} {t("of")} {steps.length}
          </div>
          <button type="button" disabled={finishing} onClick={() => void skipOnboarding()} data-selector-name="onboarding:skip"
            className="shrink-0 rounded-md px-2 py-1 text-sm font-medium text-muted-foreground disabled:opacity-50">
            {t("skipOnboarding")}
          </button>
        </div>
        <div className="flex items-center justify-between gap-2">
          <h1 className="text-2xl font-bold" data-selector-name="onboarding:title">{cur}</h1>
          <PageLog page="onboarding" />
        </div>

        {step === 0 && (
          <Field label={t("chooseLanguage")} data-selector-name="onboarding:language-field">
            <div className="grid grid-cols-2 gap-2" data-selector-name="onboarding:language-list">
              {languageOptions.map((l) => (
                <button
                  key={l.code}
                  type="button"
                  aria-checked={selectedLanguage === l.code}
                  onClick={() => void setLanguage(l.code).then(() => refresh())}
                  data-selector-name={`onboarding:language:${l.code}`}
                  className={`rounded-md border px-3 py-3 text-sm font-medium ${selectedLanguage === l.code ? "border-primary bg-primary text-primary-foreground" : "border-border bg-card"}`}
                >
                  {l.name}
                </button>
              ))}
            </div>
          </Field>
        )}

        {step === 1 && (
          <div className="space-y-2" data-selector-name="onboarding:permissions-step">
            <p className="text-sm text-muted-foreground" data-selector-name="onboarding:permissions-intro">{t("permissionsIntro")}</p>
            {permissionItems.length ? (
              <div className="space-y-2" data-selector-name="onboarding:permissions-list">
                {permissionItems.map((permission, index) => (
                  <div key={permission.id ?? index} className="rounded-md border border-border bg-background p-3" data-selector-name={`onboarding:permission:${permission.id ?? index}`}>
                    <div className="flex items-center justify-between gap-3">
                      <div className="min-w-0 flex-1">
                        <div className="text-sm font-semibold" data-selector-name={`onboarding:permission-title:${permission.id ?? index}`}>{permission.title ?? permission.name ?? t("permissions")}</div>
                        {permission.description ? <div className="mt-1 text-xs text-muted-foreground" data-selector-name={`onboarding:permission-description:${permission.id ?? index}`}>{permission.description}</div> : null}
                      </div>
                      {permission.status ? <span className={`shrink-0 whitespace-nowrap text-xs font-medium ${permission.isGranted || permission.permissionState === "unsupported" ? "text-primary" : "text-red-600 dark:text-red-300"}`} data-selector-name={`onboarding:permission-status:${permission.id ?? index}`}>{permission.isGranted ? t("permissionGranted") : permission.permissionState === "denied" ? t("permissionDenied") : permission.permissionState === "unsupported" ? t("permissionUnavailable") : t("permissionNotGranted")}</span> : null}
                    </div>
                    {isPermissionGranted(permission) || permission.permissionState === "unsupported" ? null : (
                    <button
                      type="button"
                      disabled={requestingPermission !== null || permission.action?.toLowerCase() === "unavailable" || permission.permissionState === "unsupported"}
                      onClick={async () => {
                        const id = permission.id?.toLowerCase() ?? "";
                        if (!id || requestingPermission) return;
                        if (id === "location") {
                          await requestLocationPermission();
                          return;
                        }
                        setRequestingPermission(id);
                        const result = await platformIntents.requestPermission(id);
                        if (result.ok) {
                          const confirmed = result.data as { items?: PermissionItem[] };
                          if (confirmed?.items) setData({ ...data, permissions: confirmed });
                          await refresh(true);
                        }
                        else {
                          await refresh(true);
                          if (result.errorInfo.code !== "platform_timeout") setFinishError(result.error);
                        }
                        setRequestingPermission(null);
                      }}
                      data-selector-name={`onboarding:permission-request:${permission.id ?? index}`}
                      className="mt-3 rounded-md bg-primary px-3 py-2 text-xs font-medium text-primary-foreground disabled:opacity-50"
                    >
                      {t("permissionAllow")}
                    </button>
                    )}
                  </div>
                ))}
              </div>
            ) : (
              <div className="rounded-lg bg-muted p-3 text-sm" data-selector-name="onboarding:permissions-empty">
                <span data-selector-name="onboarding:permissions-empty-title">{t("permissionStatus")}</span>
                {data.permissionsScenario ? <span className="font-medium" data-selector-name="onboarding:permissions-empty-status">: {data.permissionsScenario}</span> : null}
              </div>
            )}
            <div className="rounded-lg bg-muted/60 p-3 text-sm" data-selector-name="onboarding:permissions-summary">
              {t("permissionStatus")}: <span className="font-medium">{permissionSummary}</span>
            </div>
            <button type="button" disabled={requestingPermission !== null} data-selector-name="onboarding:permissions-request-all" onClick={async () => {
              if (requestingPermission) return;
              // One at a time: Android shows one prompt or settings screen per permission, and each must
              // come back before the next can open. Asking for all at once lost the later ones.
              const missing = permissionsToRequest(permissionItems);
              setFinishError("");
              let failure = "";
              for (const id of missing) {
                setRequestingPermission(id);
                const result = await platformIntents.requestPermission(id);
                if (result.ok && id === "location") await refreshAutomaticLocation({ force: true });
                await refresh(true);
                // Coming back late from a settings screen is not a failure; the list above shows what was granted.
                if (!result.ok && result.errorInfo.code !== "platform_timeout") failure = result.error;
              }
              if (failure) setFinishError(failure);
              setRequestingPermission(null);
            }} className="w-full rounded-md bg-primary px-4 py-2 text-sm font-medium text-primary-foreground disabled:opacity-50">{t("grantPermissions")}</button>
          </div>
        )}

        {step === 2 && (
          <div className="space-y-2 text-sm" data-selector-name="onboarding:location-step">
            {data.title || data.subtitle ? (
              <>
                {data.title && <p className="font-medium" data-selector-name="onboarding:location-title">{data.title}</p>}
                {data.subtitle && <p className="text-muted-foreground" data-selector-name="onboarding:location-subtitle">{data.subtitle}</p>}
              </>
            ) : data.canUseInternet === false && data.canUseGps === false ? (
              <p className="text-muted-foreground" data-selector-name="onboarding:location-message">{t("locationNoInternetGps")}</p>
            ) : data.canUseInternet ? (
              <p className="text-muted-foreground" data-selector-name="onboarding:location-message">{t("locationNetwork")}</p>
            ) : (
              <p className="text-muted-foreground" data-selector-name="onboarding:location-message">{t("locationGps")}</p>
            )}
            {locationVpnWarning && (
              <div className="flex items-start gap-2 rounded-md border border-warning/40 bg-warning/10 p-3 text-xs" data-selector-name="onboarding:location-vpn-warning">
                <AlertTriangle className="h-4 w-4 text-warning" />
                {t("vpnWarning")}
              </div>
            )}
            {data.location ? (
              <div className="space-y-3 rounded-md border border-border bg-background p-3" data-selector-name="onboarding:location-form">
                <div className="flex items-center justify-between gap-3">
                  <span data-selector-name="onboarding:location:gps-label">{t("useGps")}</span>
                  <button
                    type="button"
                    aria-checked={!!data.location.useGps && locationAccessReady}
                    onClick={() => {
                      if (!locationAccessReady) {
                        void requestLocationPermission();
                        return;
                      }

                      void patchLocation({ ...data.location, useGps: !data.location?.useGps });
                    }}
                    data-selector-name="onboarding:location:gps"
                    role="switch"
                    aria-label={`${t("useGps")}: ${data.location.useGps && locationAccessReady ? t("enabled") : t("disabled")}`}
                    className={cn("relative inline-block h-6 w-11 shrink-0 rounded-full transition-colors", data.location.useGps && locationAccessReady ? "bg-primary" : "bg-muted")}
                  >
                    {/* A switch like everywhere else, not an "enabled/disabled" word. */}
                    <span className={cn("absolute top-0.5 h-5 w-5 rounded-full bg-card shadow transition-all", data.location.useGps && locationAccessReady ? "left-[22px]" : "left-0.5")} />
                  </button>
                </div>
                <button
                  type="button"
                  onClick={() => void refreshGps()}
                  data-selector-name="onboarding:location:refresh-gps"
                  className="w-full rounded-md border border-border bg-card px-3 py-2 text-sm"
                >
                  {locationAccessReady ? t("refreshGps") : t("permissionAllow")}
                </button>
                <PlacePicker countries={data.location.countries ?? []} places={data.location.places ?? []}
                  countryCode={data.location.country ?? ""} city={data.location.city ?? ""} placeId={data.location.placeId}
                  latitude={data.location.latitude ?? 0} longitude={data.location.longitude ?? 0}
                  onChoose={choosePlace} selectorPrefix="onboarding:location" />
                <div className="grid grid-cols-2 gap-2">
                  <CoordinateInput label={t("latitude")} value={data.location.latitude ?? 0} selectorName="onboarding:location:latitude" onCommit={(latitude) => void patchLocation({ ...data.location, ...MANUAL_LOCATION_EDIT, latitude }, true)} />
                  <CoordinateInput label={t("longitude")} value={data.location.longitude ?? 0} selectorName="onboarding:location:longitude" onCommit={(longitude) => void patchLocation({ ...data.location, ...MANUAL_LOCATION_EDIT, longitude }, true)} />
                </div>
              </div>
            ) : null}
          </div>
        )}
      </Card>

      <div className="mt-4 flex shrink-0 justify-between" data-selector-name="onboarding:navigation">
        <button type="button" data-selector-name="onboarding:back" onClick={() => setStep((s) => Math.max(0, s - 1))} disabled={step === 0} className="rounded-md px-4 py-2 text-sm font-medium text-muted-foreground disabled:opacity-30">{t("back")}</button>
        <button
          type="button"
          disabled={finishing}
          data-selector-name="onboarding:next"
          onClick={async () => {
            if (step !== steps.length - 1) {
              setStep((current) => current + 1);
              return;
            }

            if (skipLocationStep) {
              // Location is granted: take the GPS position and finish. No position → show the location step after all.
              setFinishing(true);
              const location = await gpsLocation();
              if (!location) {
                setFinishing(false);
                setStep(LOCATION_STEP);
                return;
              }
              await finishOnboarding(location, true, true);
              return;
            }

            const location = data.location;
            await finishOnboarding(location, !!location?.useGps && locationAccessReady, true);
          }}
          className="inline-flex items-center gap-1 rounded-md bg-primary px-5 py-2 text-sm font-medium text-primary-foreground disabled:opacity-60"
        >
          {step === steps.length - 1 ? t("finish") : t("next")} <NextIcon className="h-4 w-4" />
        </button>
      </div>
      {finishError ? <p className="mt-2 shrink-0 text-sm text-destructive" data-selector-name="onboarding:error">{finishError}</p> : null}
    </div>
  );
}

function hasUsableCoordinates(latitude?: number, longitude?: number): boolean {
  return Number.isFinite(latitude) && Number.isFinite(longitude) &&
    Math.abs(latitude ?? 0) <= 90 && Math.abs(longitude ?? 0) <= 180 &&
    (Math.abs(latitude ?? 0) > 0.000001 || Math.abs(longitude ?? 0) > 0.000001);
}
