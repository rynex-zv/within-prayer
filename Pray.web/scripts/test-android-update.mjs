// Run only with an attached, already-installed Android app. Never installs an APK.
// A failed cold start stays a FAILED test; reload in finally only restores the
// user's screen after collecting the failure evidence.
import assert from 'node:assert/strict';
import {execFileSync} from 'node:child_process';
import {mkdir,writeFile} from 'node:fs/promises';
import {resolve} from 'node:path';
import {chromium} from 'playwright-core';
const out=resolve('../artifacts/android-web-update-2026-12-02/android-regression');
await mkdir(out,{recursive:true});
const adb=(...args)=>execFileSync('adb',args,{encoding:'utf8'}).trim();
const packageName='com.rynex.prayercompanion',port='9945';
const metadata=()=>adb('shell','dumpsys','package',packageName).match(/versionName=([^\s]+)/)?.[1];
const installed=metadata();
let browser,page;const result={installed,applied:false,restarted:false,errors:[]};
async function connect(){
 const pid=adb('shell','pidof',packageName).split(' ')[0];
 adb('forward',`tcp:${port}`,`localabstract:webview_devtools_remote_${pid}`);
 browser=await chromium.connectOverCDP(`http://127.0.0.1:${port}`);
 page=browser.contexts()[0].pages()[0];
}
try{
 await connect();
 await page.waitForFunction(()=>window.mauiWebber && document.querySelector('#app')?.childElementCount>0,null,{timeout:15000});
 const applied=await page.evaluate(()=>window.mauiWebber.call('mauiWebber.pullRemote',{}));
 assert.equal(applied.ok,true,JSON.stringify(applied));
 await page.waitForFunction(()=>document.querySelector('#app')?.childElementCount>0,null,{timeout:30000});
 result.applied=true;
 await browser.close();browser=undefined;
 const activity=adb('shell','cmd','package','resolve-activity','--brief',packageName).split('\n').at(-1).trim();
 adb('shell','am','force-stop',packageName);adb('shell','am','start','-n',activity);
 await new Promise(r=>setTimeout(r,3500));await connect();
 await page.screenshot({path:resolve(out,'cold-start.png')});
 const screen=await page.evaluate(()=>({url:location.href,text:document.body.innerText,version:document.querySelector('meta[name="pray-web-version"]')?.content}));
 result.screen=screen;
 assert.ok(!screen.url.startsWith('chrome-error:') && !/ERR_ACCESS_DENIED|Webpage not available/.test(screen.text),'Installed Android host denied its cached update on cold start');
 await page.waitForFunction(()=>document.querySelector('#app')?.childElementCount>0,null,{timeout:15000});
 assert.equal(metadata(),installed,'The installed APK must stay unchanged');result.restarted=true;
 console.log('PASS installed Android update and cold start without APK replacement');
}catch(e){result.errors.push(e.message);console.error('FAIL',e.message);process.exitCode=1;}
finally{
 if(page && page.url().startsWith('chrome-error:')){await page.reload().catch(()=>{});await page.waitForTimeout(2000);await page.screenshot({path:resolve(out,'recovered.png')}).catch(()=>{});}
 await writeFile(resolve(out,'result.json'),JSON.stringify(result,null,2));
 if(browser)await browser.close();
}
