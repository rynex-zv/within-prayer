/**
 * Where the showcase lives. On the web it is https://<host>/secret/preview (embeddable on another site); the
 * store screenshot server (`npm run preview:store`, 127.0.0.1 only) also keeps its old /preview address.
 * Kept free of imports: the storage layer reads it before anything else loads.
 */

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
  const trimmed = pathname.length > 1 ? pathname.replace(/\/+$/, "") : pathname;
  return bases.find((base) => trimmed === base || trimmed.startsWith(`${base}/`));
}

/** Decided once per page load: the showcase keeps its demo data in its own storage, never the visitor's app. */
export const isStorePreviewLoad = storePreviewBase() !== undefined;
