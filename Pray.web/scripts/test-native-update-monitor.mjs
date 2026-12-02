import assert from 'node:assert/strict';
import {startNativeWebUpdateMonitor} from '../src/native/nativeWebUpdateMonitor.ts';
let state={status:'idle',currentVersion:'0.0.3.658',latestVersion:'',availableVersion:'',required:false,error:''};
let current='0.0.3.658',remote='658',visible=true,fail=false,requests=0;
let minute,resume,online;
const monitor=startNativeWebUpdateMonitor({
 currentVersion:()=>current,remoteUrl:async()=> 'https://updates.test/',
 fetchManifest:async url=>{assert.equal(new URL(url).pathname,'/webber-manifest.json');assert.ok(new URL(url).searchParams.has('native-update-check'));requests++;if(fail)throw Error('offline');return{version:remote};},
 snapshot:()=>state,publish:value=>{state=value;},visible:()=>visible,
 everyMinute:check=>{minute=check;return()=>{};},onResume:check=>{resume=check;return()=>{};},onOnline:check=>{online=check;return()=>{};},
});
await monitor.check();assert.equal(state.status,'current');assert.equal(requests,1);
remote='659';minute();await monitor.check();assert.equal(state.status,'ready');assert.equal(state.availableVersion,'0.0.3.659');
console.log('PASS native update discovered by timer while app stays open, without pullRemote');
fail=true;online();await monitor.check();assert.equal(state.status,'error');assert.equal(state.availableVersion,'0.0.3.659');
fail=false;current='0.0.3.659';resume();await monitor.check();assert.equal(state.status,'current');assert.equal(state.availableVersion,'');
console.log('PASS network recovery/resume recheck and clear the badge once the actual document is current');
visible=false;const before=requests;minute();await monitor.check();assert.equal(requests,before);
visible=true;remote='660';resume();await monitor.check();assert.equal(state.availableVersion,'0.0.3.660');
state={...state,status:'applying'};remote='659';await monitor.check();assert.equal(state.status,'applying');
monitor.stop();await monitor.check();assert.equal(state.status,'applying');
console.log('PASS background checks stop while hidden and do not overwrite update application');
