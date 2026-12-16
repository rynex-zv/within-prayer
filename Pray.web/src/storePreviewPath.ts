/**
 * Where the showcase lives. On the web it is https://<host>/secret/preview (embeddable on another site); the
 * store screenshot server (`npm run preview:store`, 127.0.0.1 only) also keeps its old /preview address.
 * Imports only siteBase (itself import-free): the storage layer reads it before anything else loads.
 */
import { pathInSite } from "./siteBase";

/** Screenshot mode: frozen sky time and the fixed calendar month the store images were made with. */
export const storePreviewFixedScene = import.meta.env.DEV && import.meta.env.MODE === "store-preview";

const webPage = typeof window !== "undefined"
  && (window.location.protocol === "http:" || window.location.protocol === "https:")
  && window.location.hostname !== "app.prayadfree.local"
  && !window.mauiWebber;

const bases = storePreviewFixedScene && typeof window !== "undefined" && window.location.hostname === "127.0.0.1"
  ? ["/secret/preview", "/preview"]
  : webPage ? ["/secret/preview"] : [];

/** The showcase prefix of this page's address, or undefined when this is the real app. */
export function storePreviewBase(pathname = typeof window === "undefined" ? "" : window.location.pathname): string | undefined {
  // Seen from the site's folder: /within-prayer/secret/preview on GitHub Pages is the same showcase.
  const inSite = pathInSite(pathname);
  const trimmed = inSite.length > 1 ? inSite.replace(/\/+$/, "") : inSite;
  return bases.find((base) => trimmed === base || trimmed.startsWith(`${base}/`));
}

/** Decided once per page load: the showcase keeps its demo data in its own storage, never the visitor's app. */
export const isStorePreviewLoad = storePreviewBase() !== undefined;
