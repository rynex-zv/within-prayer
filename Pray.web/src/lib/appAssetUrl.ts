/**
 * The app's root: the folder that holds `assets/`. The site has no <base> element, so a path relative to
 * `document.baseURI` would follow the current page (on /settings/notifications, "sounds/x.wav" became
 * /settings/sounds/x.wav and the server answered with the app's HTML). Resolve from the bundle's own location
 * instead, which works for the website, the phone/Windows embedded bundle (file:// or a virtual host) and deep links.
 */
export function appRootUrl(): URL {
  const base = import.meta.env.BASE_URL;
  if (!(base === "./" || base.startsWith("../"))) return new URL(base, window.location.origin);
  const bundle = Array.from(document.scripts)
    .map((script) => script.src)
    .find((src) => /\/assets\/[^/?#]+\.js(?:[?#]|$)/.test(src));
  if (bundle) return new URL("../", bundle);
  // The dev server has no built assets: it serves everything from the site root.
  return import.meta.env.DEV ? new URL("/", window.location.origin) : new URL(".", document.baseURI);
}

/** A file shipped next to the app (sounds, adhan recordings, version files), whatever page is open. */
export function resolveAppAssetUrl(relativePath: string): URL {
  return new URL(relativePath.replace(/^\/+/, ""), appRootUrl());
}
