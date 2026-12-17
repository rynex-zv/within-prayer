import type { WebUpdateSnapshot } from './webUpdateTypes';
import { isUpdateOver, versionParts } from './versionParts.ts';

type UpdateEnvironment = {
  currentVersion: () => string;
  remoteUrl: () => Promise<string>;
  fetchManifest: (url: string) => Promise<{ version?: string; displayVersion?: string; releaseVersion?: string }>;
  snapshot: () => WebUpdateSnapshot;
  publish: (snapshot: WebUpdateSnapshot) => void;
  visible: () => boolean;
  everyMinute: (check: () => void) => () => void;
  onResume: (check: () => void) => () => void;
  onOnline: (check: () => void) => () => void;
};

// One monitor per document, independent of Settings/About mounting. Checking
// metadata never downloads/activates the bundle or reloads the WebView.
export function startNativeWebUpdateMonitor(env: UpdateEnvironment) {
  let pending: Promise<void> | undefined;
  let stopped = false;
  const check = (): Promise<void> => {
    if (pending) return pending;
    if (stopped || !env.visible()) return Promise.resolve();
    pending = (async () => {
      try {
        const url = new URL('webber-manifest.json', await env.remoteUrl());
        url.searchParams.set('native-update-check', String(Date.now()));
        const manifest = await env.fetchManifest(url.href);
        const currentVersion = env.currentVersion();
        // releaseVersion is the version as shown ("0.0.3.1111.git-5"); displayVersion is the same number in the
        // digits-only form older apps read ("0.0.3.1111.5").
        const raw = manifest.releaseVersion || manifest.displayVersion || manifest.version || '';
        if (!versionParts(raw)) throw Error('Invalid web update version');
        // A bare build number ("1112") belongs after the running version's 0.0.<epoch>.
        const latestVersion = raw.includes('.') ? raw : [...currentVersion.split('.').slice(0, 3), raw].join('.');
        // Another source (one version has "git-5", the other not) is always offered; within one source, only newer.
        const newer = isUpdateOver(latestVersion, currentVersion) ?? (versionParts(currentVersion) ? false : true);
        if (!stopped && env.snapshot().status !== 'applying') env.publish({
          status: newer ? 'ready' : 'current', currentVersion,
          latestVersion: newer ? latestVersion : currentVersion,
          availableVersion: newer ? latestVersion : '', required: false, error: '',
        });
      } catch (error) {
        if (!stopped && env.snapshot().status !== 'applying') env.publish({
          ...env.snapshot(), status: 'error', currentVersion: env.currentVersion(),
          error: error instanceof Error ? error.message : String(error),
        });
      }
    })().finally(() => { pending = undefined; });
    return pending;
  };
  const trigger=()=>{void check();};
  const dispose=[env.everyMinute(trigger),env.onResume(trigger),env.onOnline(trigger)];
  trigger();
  return {check,stop:()=>{stopped=true;dispose.forEach(dispose=>dispose());}};
}
