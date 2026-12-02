import type { WebUpdateSnapshot } from './webUpdateTypes';

type UpdateEnvironment = {
  currentVersion: () => string;
  remoteUrl: () => Promise<string>;
  fetchManifest: (url: string) => Promise<{ version?: string; displayVersion?: string }>;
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
        const raw = manifest.displayVersion || manifest.version || '';
        if (!/^\d+(?:\.\d+)*$/.test(raw)) throw Error('Invalid web update version');
        const latestVersion = raw.includes('.') ? raw : [...currentVersion.split('.').slice(0, -1), raw].join('.');
        const current = currentVersion.split('.').map(Number);
        const latest = latestVersion.split('.').map(Number);
        let newer = false;
        for (let i=0;i<Math.max(current.length,latest.length);i++) {
          const difference=(latest[i]||0)-(current[i]||0);
          if(difference){newer=difference>0;break;}
        }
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
