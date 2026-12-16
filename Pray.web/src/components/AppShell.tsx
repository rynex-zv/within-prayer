import { useEffect, useRef, type ReactNode } from "react";
import { runPageBack } from "@/lib/pageBack";
import { startBrowserPrayerAlerts } from "@/native/browserPrayerAlerts";
import { useNavigate, useRouterState } from "@tanstack/react-router";
import { BottomTabs, SideNav } from "./BottomTabs";
import { bootstrapAppState, getAppState, getLabel, interfaceLanguages, languageProxy, refreshAutomaticLocation, resumeAppState, retryBootstrapAppState, setLanguage, setOnboardingCompleted, useAppStore } from "@/state/appStore";
import { pathInSite, sitePath } from "@/siteBase";
import { addressLanguageFor, currentAddressLanguage, languagePath, openedInLanguage, ROOT_LANGUAGE, splitLanguagePath } from "@/lib/languageAddress";
import { executeCommand, updateSettingsSection } from "@/client/applicationClient";
import { MANUAL_LOCATION_EDIT } from "@/lib/locationEdit";
import { cn } from "@/lib/utils";
import { appClient } from "@/client/appClient";
import { coreContract } from "@/generated/core-contract";
import { AdhanSoundBar } from "./AdhanSoundBar";
import { WIDGET_EDITOR_ENABLED } from "@/domains/widgets/feature";
import { ProjectionBoundary } from "@/components/ProjectionBoundary";

/** Named search-engine bots only. A person's browser never matches, so people never get the crawler path
 * (no onboarding, Makkah as location); the installed apps never take it either. */
function isCrawler(): boolean {
  return typeof navigator !== "undefined" && !window.mauiWebber
    && /\b(Googlebot|Google-InspectionTool|Storebot-Google|bingbot|DuckDuckBot|YandexBot|Baiduspider|Applebot)\b/i.test(navigator.userAgent);
}

/** Pages search engines may list under their own address (also in sitemap.xml), with the key of their name and
 * description (seoTitle_<key>, seoDescription_<key> in src/i18n); every other page points at Home. */
const SEO_PAGES: Record<string, string> = { "/": "home", "/calendar": "calendar", "/qibla": "qibla", "/tasbih": "tasbih", "/qada": "qada" };
const OG_LOCALES: Record<string, string> = { en: "en_US", ar: "ar_AR", fr: "fr_FR", es: "es_ES", tr: "tr_TR", id: "id_ID" };

function setHeadMeta(attribute: "name" | "property", key: string, content: string) {
  let meta = document.head.querySelector<HTMLMetaElement>(`meta[${attribute}="${key}"]`);
  if (!meta) {
    meta = document.createElement("meta");
    meta.setAttribute(attribute, key);
    document.head.appendChild(meta);
  }
  meta.content = content;
}

const TAB_ROUTES = ["/", "/calendar", "/qibla", "/tasbih", "/qada", "/settings"];
/** Routes without app navigation (full-screen flows). */
const CHROMELESS_ROUTES = ["/onboarding", "/alarm", "/widget-companion"];
/** Routes whose layout uses the whole window width on large screens; the rest stay at a readable width. */
const FULL_WIDTH_ROUTES = ["/", "/calendar", "/qibla", "/tasbih", "/qada"];
const INSPECTABLE_ROUTES = [
  "/",
  "/calendar",
  "/qibla",
  "/tasbih",
  "/qada",
  "/qada/session",
  "/qada/add",
  "/qada/plan",
  "/qada/history",
  "/qada/settings",
  "/settings",
  // Old addresses of pages that moved (native links and scripts still use them): each redirects to the new place.
  "/settings/home",
  "/settings/tasbih",
  "/settings/alarms",
  "/settings/locations",
  "/settings/theme",
  "/settings/adhan",
  "/settings/notifications",
  "/settings/permissions",
  "/settings/alerts",
  "/tasbih/edit",
  "/alarm/adhkar",
  "/settings/adhkar",
  "/settings/about",
  "/settings/credits",
  ...(WIDGET_EDITOR_ENABLED ? ["/settings/widgets" as const] : []),
  ...(WIDGET_EDITOR_ENABLED ? ["/widget-companion" as const] : []),
  "/onboarding",
  "/alarm",
] as const;

declare global {
  interface Window {
    prayerCompanion?: {
      getRoutes: () => readonly string[];
      isReady: () => boolean;
      navigate: (route: string) => Promise<boolean>;
      currentRoute: () => string;
      /** One RPC through the selected backend (WASM in a browser, native in the apps); used by cross-platform parity checks. */
      call: (name: string, payload?: unknown) => Promise<unknown>;
      inspect: () => {
        route: string;
        lang: string;
        dir: string;
        selectors: { name: string; tag: string; text: string; value?: string; checked?: boolean }[];
      };
      click: (selectorName: string) => boolean;
      setValue: (selectorName: string, value: string | number | boolean) => Promise<boolean>;
    };
  }
}

export function AppShell({ children }: { children: ReactNode }) {
  const shell = useAppStore((state) => ({
    language: state.languageObject.code,
    direction: state.languageObject.direction,
    onboardingCompleted: state.onboardingCompleted,
    bootstrapStatus: state.bootstrapStatus,
    bootstrapError: state.fieldSync["shell.bootstrap"]?.error,
    startupRoute: state.startupRoute,
    startupIntent: state.startupIntent,
  }));
  const pathname = useRouterState({ select: (s) => s.location.pathname });
  const navigate = useNavigate();
  const routeStack = useRef<string[]>([]);
  const routeIndex = useRef(0);
  const nativeNavigation = useRef(false);
  const handledStartupIntent = useRef<string | null>(null);

  useEffect(() => {
    void bootstrapAppState().catch((error) => console.error("Application bootstrap failed", error));
  }, []);

  // Browser only: prayer-time notification + adhan while the app is open (native hosts schedule with the OS).
  useEffect(() => {
    if (shell.bootstrapStatus !== "ready") return;
    return startBrowserPrayerAlerts();
  }, [shell.bootstrapStatus]);

  useEffect(() => {
    if (shell.bootstrapStatus !== "ready" || !["/", "/calendar", "/settings/locations"].includes(pathname)) return;
    void refreshAutomaticLocation();
    const timer = window.setInterval(() => { void refreshAutomaticLocation(); }, 5 * 60 * 1000);
    return () => window.clearInterval(timer);
  }, [pathname, shell.bootstrapStatus]);

  useEffect(() => {
    let backgroundedAt = 0;
    const onVisibility = () => {
      if (document.visibilityState === "hidden") {
        backgroundedAt = Date.now();
        return;
      }
      if (backgroundedAt > 0 && Date.now() - backgroundedAt >= 60_000) void resumeAppState();
      backgroundedAt = 0;
    };
    const onPageShow = (event: PageTransitionEvent) => { if (event.persisted) void resumeAppState(); };
    document.addEventListener("visibilitychange", onVisibility);
    window.addEventListener("pageshow", onPageShow);
    return () => {
      document.removeEventListener("visibilitychange", onVisibility);
      window.removeEventListener("pageshow", onPageShow);
    };
  }, []);

  useEffect(() => {
    if (shell.bootstrapStatus !== "ready" || !shell.startupIntent) {
      return;
    }

    const route = shell.startupRoute || "/";
    if (!INSPECTABLE_ROUTES.includes(route as (typeof INSPECTABLE_ROUTES)[number])) {
      return;
    }

    const intentKey = `${shell.startupIntent}:${route}`;
    if (handledStartupIntent.current === intentKey) {
      return;
    }

    handledStartupIntent.current = intentKey;
    if (pathname !== route) {
      void navigate({ to: route as (typeof INSPECTABLE_ROUTES)[number], replace: true });
    }
  }, [navigate, pathname, shell.bootstrapStatus, shell.startupIntent, shell.startupRoute]);

  // index.html names Home as the canonical address; the main pages are their own (Qibla is not a copy of Home).
  // Someone who opens /ar/... before choosing a language gets Arabic (onboarding starts in it). A language they
  // already chose stays. Runs before the onboarding redirect below, so crawlers render that language too.
  const appliedAddressLanguage = useRef(false);
  useEffect(() => {
    if (shell.bootstrapStatus !== "ready" || appliedAddressLanguage.current) return;
    appliedAddressLanguage.current = true;
    if (openedInLanguage && !shell.onboardingCompleted && shell.language !== openedInLanguage) void setLanguage(openedInLanguage);
  }, [shell.bootstrapStatus, shell.language, shell.onboardingCompleted]);

  // Opened on a language address, the address follows the app language (choosing French on /ar/qibla → /fr/qibla).
  useEffect(() => {
    if (!openedInLanguage || currentAddressLanguage() === shell.language) return;
    addressLanguageFor(shell.language);
    const [, rest] = splitLanguagePath(pathInSite(window.location.pathname));
    window.history.replaceState(window.history.state, "", sitePath(languagePath(shell.language, rest)) + window.location.search + window.location.hash);
  }, [shell.language]);

  // What search engines read: this page's own name, description and address in the current language, and where
  // the same page is in the other languages (hreflang). index.html holds the English Home values as a fallback.
  const labels = useAppStore((state) => state.languageObject.labels);
  useEffect(() => {
    const page = SEO_PAGES[pathname];
    const label = (key: string) => labels[key] ?? getLabel(key);
    const title = label(`seoTitle_${page ?? "home"}`);
    const description = label(`seoDescription_${page ?? "home"}`);
    const canonical = document.querySelector<HTMLLinkElement>('link[rel="canonical"]');
    const origin = canonical ? new URL(canonical.href).origin : window.location.origin;
    const path = page ? pathname : "/";
    const address = origin + languagePath(shell.language, path);
    document.title = title;
    setHeadMeta("name", "description", description);
    setHeadMeta("property", "og:title", title);
    setHeadMeta("property", "og:description", description);
    setHeadMeta("property", "og:url", address);
    setHeadMeta("property", "og:locale", OG_LOCALES[shell.language] ?? "en_US");
    setHeadMeta("name", "twitter:title", title);
    setHeadMeta("name", "twitter:description", description);
    if (canonical) canonical.href = address;
    document.head.querySelectorAll("link[data-language-alternate]").forEach((link) => link.remove());
    if (!page) return;
    for (const language of [...interfaceLanguages.map((item) => item.code), "x-default"]) {
      const link = document.createElement("link");
      link.rel = "alternate";
      link.hreflang = language;
      link.href = origin + languagePath(language === "x-default" ? ROOT_LANGUAGE : language, path);
      link.dataset.languageAlternate = "";
      document.head.appendChild(link);
    }
  }, [labels, pathname, shell.language]);

  useEffect(() => {
    if (shell.bootstrapStatus !== "ready" || shell.startupIntent === "alarm" || shell.onboardingCompleted || window.__prayAutomationActive === true || pathname === "/onboarding" || pathname === "/alarm" || pathname === "/test") {
      return;
    }

    // Search engines always arrive as a fresh install. Sending them to onboarding (noindex) hid every page from
    // Google, so a crawler skips it like the Skip button does and sees the page at the address it asked for.
    // A crawler has no GPS and no saved place: Makkah (its own storage only) gives it real times and a calendar
    // instead of "location missing" errors.
    if (isCrawler()) {
      void (async () => {
        await updateSettingsSection("locations", { ...MANUAL_LOCATION_EDIT, country: "SA", countryName: "Saudi Arabia",
          city: "Makkah", latitude: 21.4225, longitude: 39.8262, timeZoneId: "Asia/Riyadh" });
        const done = await executeCommand("onboarding.complete");
        if (done.ok) setOnboardingCompleted(true);
      })();
      return;
    }

    void navigate({ to: "/onboarding", replace: true });
  }, [navigate, pathname, shell.bootstrapStatus, shell.onboardingCompleted]);

  useEffect(() => {
    // Onboarding is where a fresh install starts: nothing before it to go back to, so back closes the app there.
    if (routeStack.current.length === 0 || pathname === "/onboarding") {
      routeStack.current = [pathname];
      routeIndex.current = 0;
      return;
    }

    if (nativeNavigation.current) {
      nativeNavigation.current = false;
      return;
    }

    if (routeStack.current[routeIndex.current] === pathname) {
      return;
    }

    routeStack.current = routeStack.current.slice(0, routeIndex.current + 1);
    routeStack.current.push(pathname);
    routeIndex.current = routeStack.current.length - 1;
  }, [pathname]);

  useEffect(() => {
    const navigateDirection = (direction: "back" | "forward") => {
      if (direction === "back") {
        if (runPageBack()) {
          return true;
        }
        if (routeIndex.current <= 0) {
          return false;
        }

        routeIndex.current -= 1;
      } else {
        if (routeIndex.current >= routeStack.current.length - 1) {
          return false;
        }

        routeIndex.current += 1;
      }

      nativeNavigation.current = true;
      void navigate({ to: routeStack.current[routeIndex.current] });
      return true;
    };

    const installNavigationHandler = () => {
      if (!window.mauiWebber) {
        return;
      }

      window.mauiWebber.navigation = {
        canGoBack: () => routeIndex.current > 0,
        canGoForward: () => routeIndex.current < routeStack.current.length - 1,
        back: () => navigateDirection("back"),
        forward: () => navigateDirection("forward"),
      };
    };

    const handleNavigationEvent = (event: Event) => {
      const customEvent = event as CustomEvent<{ direction?: string; handled?: boolean }>;
      const direction = customEvent.detail?.direction;
      if (direction !== "back" && direction !== "forward") {
        return;
      }

      if (!navigateDirection(direction)) {
        return;
      }

      customEvent.detail.handled = true;
      customEvent.preventDefault();
    };

    installNavigationHandler();
    window.addEventListener("mauiwebber:ready", installNavigationHandler);
    window.addEventListener("mauiwebber:navigation", handleNavigationEvent);

    return () => {
      window.removeEventListener("mauiwebber:ready", installNavigationHandler);
      window.removeEventListener("mauiwebber:navigation", handleNavigationEvent);
      if (window.mauiWebber) {
        window.mauiWebber.navigation = null;
      }
    };
  }, [navigate]);

  useEffect(() => {
    window.prayerCompanion = {
      getRoutes: () => INSPECTABLE_ROUTES,
      isReady: () => getAppState().bootstrapStatus === "ready",
      navigate: async (route: string) => {
        if (!INSPECTABLE_ROUTES.includes(route as (typeof INSPECTABLE_ROUTES)[number])) {
          return false;
        }

        await navigate({ to: route });
        return true;
      },
      currentRoute: () => pathname,
      call: async (name: string, payload?: unknown) => {
        const contract = coreContract.rpcContracts.find((item) => item.name === name);
        if (!contract) throw new Error(`Unknown RPC ${name}`);
        const domain = (contract as { domain?: string }).domain ?? name.split(".")[0];
        const result = contract.kind === "query"
          ? await appClient.query({ name, payload, domain, projectionKey: `parity.${name}`, ifRevision: 0 })
          : await appClient.command({ name, payload, domain });
        if (!result.ok) throw new Error(result.error.message);
        return result.data;
      },
      inspect: () => ({
        route: pathname,
        lang: shell.language,
        dir: shell.direction,
        selectors: Array.from(document.querySelectorAll<HTMLElement>("[data-selector-name]")).map((element) => ({
          name: element.dataset.selectorName ?? "",
          tag: element.tagName.toLowerCase(),
          text: element.innerText?.trim().slice(0, 120) ?? "",
          value: element.isContentEditable
            ? element.textContent?.trim()
            : element instanceof HTMLInputElement || element instanceof HTMLSelectElement
            ? element.value
            : undefined,
          checked: element instanceof HTMLInputElement && element.type === "checkbox"
            ? element.checked
            : element.getAttribute("aria-checked") === "true"
              ? true
              : element.getAttribute("aria-checked") === "false"
                ? false
                : undefined,
        })),
      }),
      click: (selectorName: string) => {
        const element = document.querySelector<HTMLElement>(`[data-selector-name="${CSS.escape(selectorName)}"]`);
        if (!element) {
          return false;
        }

        element.click();
        return true;
      },
      setValue: async (selectorName: string, value: string | number | boolean) => {
        const element = document.querySelector<HTMLElement>(`[data-selector-name="${CSS.escape(selectorName)}"]`);
        if (element?.isContentEditable) {
          element.textContent = String(value);
          element.dispatchEvent(new Event("input", { bubbles: true }));
          await new Promise<void>((resolve) => requestAnimationFrame(() => resolve()));
          element.dispatchEvent(new FocusEvent("blur", { bubbles: true }));
          return true;
        }

        if (!(element instanceof HTMLInputElement || element instanceof HTMLSelectElement || element instanceof HTMLTextAreaElement)) {
          return false;
        }

        const requested = String(value);
        const next = element instanceof HTMLSelectElement
          ? Array.from(element.options).find((option) => option.value.localeCompare(requested, undefined, { sensitivity: "accent" }) === 0)?.value ?? requested
          : requested;
        const valueSetter = Object.getOwnPropertyDescriptor(Object.getPrototypeOf(element), "value")?.set;
        valueSetter?.call(element, next);
        element.dispatchEvent(new Event("input", { bubbles: true }));
        element.dispatchEvent(new Event("change", { bubbles: true }));
        await new Promise<void>((resolve) => requestAnimationFrame(() => resolve()));
        element.dispatchEvent(new FocusEvent("blur", { bubbles: true }));
        await new Promise<void>((resolve) => requestAnimationFrame(() => resolve()));
        return true;
      },
    };

    return () => {
      delete window.prayerCompanion;
    };
  }, [navigate, pathname, shell.bootstrapStatus, shell.direction, shell.language]);

  // No page renders before the program says whether onboarding is finished: on a fresh install Today used to render
  // for a moment without a location (an error screen) before moving to onboarding. Onboarding itself is only due when
  // the program's settings say it was never finished, so an update never shows it again.
  const passThrough = pathname === "/onboarding" || pathname === "/alarm" || pathname === "/test";
  const onboardingDue = shell.bootstrapStatus === "ready" && !shell.onboardingCompleted && shell.startupIntent !== "alarm" && window.__prayAutomationActive !== true;
  const holdPage = !passThrough && (onboardingDue || (shell.bootstrapStatus !== "ready" && shell.bootstrapStatus !== "error"));
  const showTabs = TAB_ROUTES.includes(pathname) && !holdPage;

  if (pathname === "/widget-companion") {
    return <>{shell.bootstrapStatus === "error" ? <div role="alert">{shell.bootstrapError}</div> : children}</>;
  }

  const showSideNav = !CHROMELESS_ROUTES.some((route) => pathname.startsWith(route));
  const wideRoute = FULL_WIDTH_ROUTES.includes(pathname) || pathname.startsWith("/settings");

  return (
    <div className="min-h-screen w-full bg-background md:flex md:h-screen md:overflow-hidden">
      {/* A phone that draws the app under its see-through status bar: the page colour sits along the top of the bar
          and fades out by its bottom edge, so scrolled content never runs under the icons and there is no hard edge. Its height comes from
          the bar itself, so on a phone that keeps the app below its status bar (and in a browser or on a desktop) it is
          zero and nothing is drawn: never a second bar. */}
      <div
        aria-hidden
        className="pointer-events-none fixed inset-x-0 top-0 z-50"
        style={{ height: "env(safe-area-inset-top)", background: "linear-gradient(to bottom, var(--color-background) 35%, transparent)" }}
        data-selector-name="app:status-bar"
      />
      {showSideNav ? <SideNav labels={languageProxy} /> : null}
      <div
        className="relative flex min-h-screen w-full min-w-0 flex-1 flex-col bg-background md:min-h-0"
        data-selector-name="app-shell"
      >
        {showSideNav ? <AdhanSoundBar /> : null}
        <main
          key={pathname}
          className={cn(
			  "safe-top min-h-0 flex-1 px-4 pt-3 pb-24 animate-in fade-in duration-150 md:px-8 md:pt-6 md:pb-8 xl:px-10 overflow-y-auto overflow-x-clip"
          )}
          data-selector-name={`route:${pathname}`}
        >
          <div className={cn("mx-auto w-full", !wideRoute && "max-w-3xl")}>
          {shell.bootstrapStatus === "error" ? (
            <div role="alert" data-selector-name="app:bootstrap-error" className="mx-auto mt-12 max-w-md rounded-xl border border-destructive/30 bg-destructive/10 p-5 text-center">
              <h1 className="text-lg font-semibold text-destructive">{languageProxy.errorSomethingWentWrong}</h1>
              <p className="mt-2 text-sm text-muted-foreground">{shell.bootstrapError}</p>
              <button
                type="button"
                data-selector-name="app:bootstrap-retry"
                className="mt-4 rounded-md bg-primary px-4 py-2 text-sm font-medium text-primary-foreground"
                onClick={() => void retryBootstrapAppState()}
              >
                {languageProxy.errorTryAgain}
              </button>
            </div>
          ) : holdPage ? null : <ProjectionBoundary key={pathname}>{children}</ProjectionBoundary>}
          </div>
        </main>
        {showTabs ? <BottomTabs labels={languageProxy} /> : null}
      </div>
    </div>
  );
}
