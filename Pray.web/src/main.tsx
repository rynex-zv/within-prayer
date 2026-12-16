import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { RouterProvider } from "@tanstack/react-router";

import "@fontsource/inter/400.css";
import "@fontsource/inter/500.css";
import "@fontsource/inter/600.css";
import "@fontsource/inter/700.css";
import "@fontsource/amiri/400.css";
import "@fontsource/amiri/700.css";
import "./styles.css";
import { interfaceLabelsPayload } from "@/state/appStore";

import { getRouter } from "./router";
import { automationEnabled, latchAutomationRuntime } from "./automation/config";
import { preloadBrowserBackend } from "./native/browserAppBackend";
import { completeWebBoot, reportWebBoot } from "./native/webBoot";
import { startDiagnostics } from "./diagnostics";
import { isStorePreviewLoad } from "./storePreviewPath";
import { languageRewrite } from "./lib/languageAddress";

const root = document.getElementById("app");

if (!root) {
  throw new Error("Missing #app root element.");
}

async function startApplication() {
  // The showcase at /secret/preview: the real app on demo data, kept apart from the visitor's own storage.
  const preview = isStorePreviewLoad ? await import("./storePreview") : undefined;
  if (preview?.isPreviewSettings()) {
    createRoot(root!).render(<preview.StorePreviewSettings />);
    completeWebBoot();
    return;
  }
  if (preview?.isLockWidgetsPreview()) {
    createRoot(root!).render(<preview.StoreLockWidgetsPreview />);
    completeWebBoot();
    return;
  }

  if (!window.mauiWebber && window.location.protocol !== "file:" && window.location.hostname !== "app.prayadfree.local") {
    reportWebBoot("loading", undefined, "Initializing shared calculation engine");
    await preloadBrowserBackend(interfaceLabelsPayload(), preview?.isPreviewPage() ? preview.prepareStorePreview : undefined);
    if (preview?.isPreviewPage()) await preview.prepareStorePreviewCalendar();
  }

  const shouldRunAutomation = import.meta.env.VITE_PRAY_AUTOMATION === "true" && automationEnabled();
  if (shouldRunAutomation) {
    latchAutomationRuntime();
  }

  // The showcase has its own addresses; everywhere else /ar/... etc. are the language addresses for search engines.
  const router = getRouter(preview?.isPreviewPage() ? preview.previewRewrite : languageRewrite);
  createRoot(root!).render(
    <StrictMode>
      <RouterProvider router={router} />
    </StrictMode>,
  );
  completeWebBoot();
  // Embedded on another site, the showcase takes screen/language messages instead of frame reloads.
  if (preview?.isPreviewPage()) preview.connectEmbedder(router as never);
  // Opt-in crash and performance reports; installs nothing unless the person turned them on.
  if (!preview) {
    startDiagnostics({
      bootMs: typeof performance !== "undefined" ? performance.now() : undefined,
      subscribeRoute: (onRoute) => router.subscribe("onResolved", (event) => onRoute(event.toLocation.pathname)),
    });
  }

  if (shouldRunAutomation) {
    const { startAutomationRun } = await import("./automation/runner");
    await startAutomationRun();
  }
}

void startApplication().catch((error) => {
  const message = error instanceof Error ? error.message : String(error);
  console.error("Application startup failed", error);
  reportWebBoot(navigator.onLine ? "failed" : "offline", undefined, message);
});
