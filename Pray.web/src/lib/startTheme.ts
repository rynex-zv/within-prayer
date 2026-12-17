import { isStorePreviewLoad } from "../storePreviewPath";

/**
 * Remembers whether the app was last shown dark, so the inline script in index.html can paint the very first frame
 * in the right background before any code loads. Only a paint hint: settings stay with the program.
 */
export function rememberStartTheme(isDark: boolean): void {
  // The showcase is always dark; its theme is not the visitor's.
  if (isStorePreviewLoad) return;
  try {
    localStorage.setItem("pray-dark", isDark ? "1" : "0");
  } catch {
    // Storage blocked: index.html starts dark, the default theme.
  }
}
