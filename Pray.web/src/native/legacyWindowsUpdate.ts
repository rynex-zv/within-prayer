import type { WebUpdateSnapshot } from './webUpdateTypes';
import { compareVersionParts, versionParts } from './versionParts.ts';

// Old Windows hosts download/activate the slot, then fail while trying to
// remap WebView2 from a worker thread. A downloaded (version-tagged) frontend
// is already mapped to that same active directory, so a clean reload can
// finish activation without replacing the installed Windows executable.
export function canReloadLegacyWindowsUpdate(error: string, hostname: string, bundledVersion: string): boolean {
  return hostname === 'app.prayadfree.local' && Boolean(bundledVersion)
    && /This method can only be called from the thread that created the object/i.test(error);
}

export function legacyWindowsReloadUrl(href: string): string {
  const current = new URL(href);
  // The page the app opened: index.html, or app.html for an update from a site in a folder (GitHub Pages).
  const entry = /^\/[^/]+\.html$/.test(current.pathname) ? current.pathname : '/index.html';
  const target = new URL(entry, current.origin);
  target.hash = current.hash || (current.pathname === entry || current.pathname === '/' ? '/' : current.pathname + current.search);
  return target.href;
}

export function normalizeNativeWebUpdate(snapshot: WebUpdateSnapshot, bundledVersion: string): WebUpdateSnapshot {
  if (!bundledVersion) return snapshot;
  const available = snapshot.availableVersion;
  const currentParts = versionParts(bundledVersion) ?? [];
  const availableParts = /^\d+$/.test(available)
    ? [...currentParts.slice(0, -1), Number(available)] : versionParts(available);
  const alreadyRunning = Boolean(available) && !!availableParts && compareVersionParts(availableParts, currentParts) <= 0;
  return alreadyRunning
    ? { ...snapshot, status: 'current', currentVersion: bundledVersion, latestVersion: bundledVersion, availableVersion: '', required: false, error: '' }
    : { ...snapshot, currentVersion: bundledVersion };
}
