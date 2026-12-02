import { executeCommand } from '@/client/applicationClient';
import { getSelectedBackendKind } from './mauiWebberClient';
import { startNativeWebUpdateMonitor } from './nativeWebUpdateMonitor';
import type { WebUpdateSnapshot } from './webUpdateTypes';

let starting: Promise<void> | undefined;
export function publishNativeWebUpdate(snapshot: WebUpdateSnapshot): void {
  window.__prayNativeWebUpdate=snapshot;
  window.dispatchEvent(new Event('pray:native-web-update'));
}
export function ensureNativeWebUpdateMonitoring(): Promise<void> {
  return starting ??= (async()=>{
    if (window.__prayWebUpdate || await getSelectedBackendKind() !== 'maui') return;
    startNativeWebUpdateMonitor({
      currentVersion:()=>document.querySelector<HTMLMetaElement>('meta[name="pray-web-version"]')?.content ?? '',
      remoteUrl:async()=>{
        const response=await executeCommand<{url:string}>('mauiWebber.getRemoteUrl');
        if(!response.ok)throw Error(response.error);
        return response.data.url;
      },
      fetchManifest:async url=>{
        const response=await fetch(url,{cache:'no-store',signal:AbortSignal.timeout(10000)});
        if(!response.ok)throw Error(`Web update check failed (${response.status})`);
        return response.json();
      },
      snapshot:()=>window.__prayNativeWebUpdate ?? {status:'idle',currentVersion:'',latestVersion:'',availableVersion:'',required:false,error:''},
      publish:publishNativeWebUpdate,
      visible:()=>document.visibilityState!=='hidden',
      everyMinute:check=>{const timer=setInterval(check,60000);return()=>clearInterval(timer);},
      onResume:check=>{
        document.addEventListener('visibilitychange',check);window.addEventListener('pageshow',check);
        return()=>{document.removeEventListener('visibilitychange',check);window.removeEventListener('pageshow',check);};
      },
      onOnline:check=>{window.addEventListener('online',check);return()=>window.removeEventListener('online',check);},
    });
  })().catch(error=>{starting=undefined;console.error('[pray.update] monitor startup failed',error);});
}
