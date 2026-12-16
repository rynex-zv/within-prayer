/**
 * The folder the website is served from: "/" on pray.rynex.nl, "/within-prayer/" on GitHub Pages. Read from the
 * running bundle's own address (index.html loads /<base>/assets/<entry>.js), so one build works in any folder and
 * nothing is configured per host. The embedded phone/Windows bundle and the dev server are "/".
 * Kept free of imports: the storage and showcase code read it before anything else loads.
 */
function detectSiteBase(): string {
  if (typeof document === "undefined" || import.meta.env.DEV) return "/";
  const { protocol } = window.location;
  if (protocol !== "http:" && protocol !== "https:") return "/";
  const bundle = Array.from(document.scripts)
    .map((script) => script.src)
    .find((src) => /\/assets\/[^/?#]+\.js(?:[?#]|$)/.test(src));
  if (!bundle) return "/";
  const url = new URL("../", bundle);
  return url.origin === window.location.origin ? url.pathname : "/";
}

/** Always starts and ends with "/". */
export const siteBase = detectSiteBase();

/** An address inside the site: sitePath("/qada") is "/qada" here and "/within-prayer/qada" on GitHub Pages. */
export function sitePath(path: string): string {
  return `${siteBase}${path.replace(/^\/+/, "")}`;
}

/** A page address seen from the site's root ("/within-prayer/qada" → "/qada"); the address itself when outside. */
export function pathInSite(pathname: string): string {
  if (siteBase === "/") return pathname;
  if (`${pathname}/` === siteBase) return "/";
  return pathname.startsWith(siteBase) ? `/${pathname.slice(siteBase.length)}` : pathname;
}
