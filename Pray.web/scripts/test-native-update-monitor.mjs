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
// GitHub builds: 0.0.3.1111.git-005 is newer than 1111 and older than 1112; older apps read displayVersion instead.
let manifest={};
const git=startNativeWebUpdateMonitor({
 currentVersion:()=>current,remoteUrl:async()=> 'https://updates.test/',fetchManifest:async()=>manifest,
 snapshot:()=>state,publish:value=>{state=value;},visible:()=>true,
 everyMinute:()=>()=>{},onResume:()=>()=>{},onOnline:()=>()=>{},
});
state={status:'idle',currentVersion:'',latestVersion:'',availableVersion:'',required:false,error:''};
current='0.0.3.1111';manifest={version:'1111.005',displayVersion:'0.0.3.1111.5',releaseVersion:'0.0.3.1111.git-005'};
await git.check();assert.equal(state.status,'ready');assert.equal(state.availableVersion,'0.0.3.1111.git-005');
current='0.0.3.1111.git-005';await git.check();assert.equal(state.status,'current');
manifest={...manifest,releaseVersion:'0.0.3.1111.git-010'};await git.check();assert.equal(state.availableVersion,'0.0.3.1111.git-010');
// Switching sources: a different shape (git-N or not) is always an update, both ways.
current='0.0.3.1112';await git.check();assert.equal(state.status,'ready');assert.equal(state.availableVersion,'0.0.3.1111.git-010');
current='0.0.3.1111.git-010';await git.check();assert.equal(state.status,'current');
current='0.0.3.1111.git-011';await git.check();assert.equal(state.status,'current');
current='0.0.3.1111.git-005';manifest={version:'1112',displayVersion:'0.0.3.1112'};await git.check();assert.equal(state.availableVersion,'0.0.3.1112');
current='0.0.3.1111.git-005';manifest={version:'1110',displayVersion:'0.0.3.1110'};await git.check();assert.equal(state.availableVersion,'0.0.3.1110');
current='0.0.3.1112';manifest={version:'1111',displayVersion:'0.0.3.1111'};await git.check();assert.equal(state.status,'current');
current='0.0.3.1111.git-005';manifest={version:'1112'};await git.check();assert.equal(state.availableVersion,'0.0.3.1112');
current='0.0.0.0.x-0';manifest={version:'1',displayVersion:'0.0.0.0.1',releaseVersion:'0.0.0.0.x-1'};await git.check();assert.equal(state.availableVersion,'0.0.0.0.x-1');
manifest={version:'1',displayVersion:'0.0.3.1111.git-'};await git.check();assert.equal(state.status,'error');
git.stop();
console.log('PASS GitHub build versions (0.0.3.1111.git-005, 0.0.0.0.x-0): another source always updates, one source only newer');
console.log('PASS background checks stop while hidden and do not overwrite update application');
