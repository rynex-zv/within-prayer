import type { WebUpdateSnapshot } from './webUpdateTypes';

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
  const target = new URL('/index.html', current.origin);
  target.hash = current.hash || (current.pathname === '/index.html' || current.pathname === '/' ? '/' : current.pathname + current.search);
  return target.href;
}

export function normalizeNativeWebUpdate(snapshot: WebUpdateSnapshot, bundledVersion: string): WebUpdateSnapshot {
  if (!bundledVersion) return snapshot;
  const available = snapshot.availableVersion;
  const currentParts = bundledVersion.split('.').map(Number);
  const availableParts = /^\d+$/.test(available)
    ? [...currentParts.slice(0, -1), Number(available)] : available.split('.').map(Number);
  let comparison = 0;
  for (let i = 0; i < Math.max(currentParts.length, availableParts.length); i++) {
    comparison = (availableParts[i] ?? 0) - (currentParts[i] ?? 0);
    if (comparison !== 0) break;
  }
  const alreadyRunning = Boolean(available) && availableParts.every(Number.isFinite) && comparison <= 0;
  return alreadyRunning
    ? { ...snapshot, status: 'current', currentVersion: bundledVersion, latestVersion: bundledVersion, availableVersion: '', required: false, error: '' }
    : { ...snapshot, currentVersion: bundledVersion };
}
