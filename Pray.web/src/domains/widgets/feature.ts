import { isRemoteWebRuntime } from "@/native/webBoot";
import { isStorePreviewLoad } from "@/storePreviewPath";

/**
 * The widget editor (Settings → Widgets) belongs to the installed apps, which can place widgets on the home screen,
 * lock screen or Widgets board. The website has no widgets of its own, so there it stays a development tool,
 * except in the showcase (/secret/preview), which shows what the installed apps can do.
 */
export const WIDGET_EDITOR_ENABLED =
  import.meta.env.DEV ||
  import.meta.env.VITE_WIDGET_DEVELOPMENT === "true" ||
  import.meta.env.MODE === "phone" ||
  isStorePreviewLoad ||
  !isRemoteWebRuntime();
