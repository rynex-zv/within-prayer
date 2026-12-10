// Real MAUI/WebView2 regression: apply an update over the bridge, prove that
// the new entry rendered, then restart the SAME executable and prove it again.
// Requires Debug -p:PrayAutomation=true; refuses the user's settings backend.
import assert from 'node:assert/strict';
import {spawn} from 'node:child_process';
import {readFile,mkdir,writeFile} from 'node:fs/promises';
import {resolve} from 'node:path';
import {createHash} from 'node:crypto';
import {createServer} from 'node:http';
import {chromium} from 'playwright-core';
const root=resolve('..'),port=9947;
const exe=process.argv[2]||resolve(root,'WithinPrayer/bin/Debug/net10.0-windows10.0.19041.0/win-x64/WithinPrayer.exe');
const dist=resolve(process.env.PRAY_UPDATE_TEST_DIST||'.web-staging');
const out=resolve(root,'artifacts/android-web-update-2026-12-02/windows-regression');
await mkdir(out,{recursive:true});
const manifest=JSON.parse(await readFile(resolve(dist,'webber-manifest.json'),'utf8'));
const version=String(Date.now()),displayVersion=`0.0.3.${version}`;
const html=(await readFile(resolve(dist,'index.html'),'utf8')).replace(/(<meta name="pray-web-version" content=")[^"]+/,`$1${displayVersion}`);
manifest.version=version;manifest.displayVersion=displayVersion;manifest.cacheVersion=displayVersion;
manifest.files.find(f=>f.path==='index.html').sha256=createHash('sha256').update(html).digest('hex');
const mime=p=>p.endsWith('.js')?'text/javascript':p.endsWith('.css')?'text/css':p.endsWith('.html')?'text/html':p.endsWith('.wasm')?'application/wasm':'application/octet-stream';
const server=createServer(async(req,res)=>{try{const p=new URL(req.url,'http://localhost').pathname.slice(1);res.setHeader('Content-Type',mime(p));res.end(p==='webber-manifest.json'?JSON.stringify(manifest):p==='index.html'?html:await readFile(resolve(dist,p)));}catch{res.statusCode=404;res.end();}});
await new Promise(r=>server.listen(0,'127.0.0.1',r));
let app,browser,page,originalUrl;
const errors=[];
async function start(){
 app=spawn(exe,[],{windowsHide:true,stdio:'ignore',env:{...process.env,PRAY_AUTOMATION:'true',PRAY_WEBVIEW2_DEBUG_PORT:String(port),PRAY_BRIDGE_TRACE:'false'}});
 for(let i=0;i<60;i++){try{browser=await chromium.connectOverCDP(`http://127.0.0.1:${port}`);break;}catch{await new Promise(r=>setTimeout(r,500));}}
 assert.ok(browser,'Native Windows debugging endpoint did not start');
 for(let i=0;i<60;i++){page=browser.contexts().flatMap(c=>c.pages()).find(p=>p.url().includes('app.prayadfree.local'));if(page)break;await new Promise(r=>setTimeout(r,250));}
 assert.ok(page,'Native app page did not start');
 page.on('pageerror',e=>errors.push(e.message));
 await page.waitForFunction(()=>window.mauiWebber && document.querySelector('#app')?.childElementCount>0,null,{timeout:60000});
 const bootstrap=await page.evaluate(()=>window.mauiWebber.call('app.bootstrap',{}));
 assert.equal(bootstrap.data?.projections?.capabilities?.automation,true,'Refusing to test against real user settings');
 return bootstrap.data.projections.shell;
}
async function stop(){if(browser){await browser.close();browser=undefined;}if(app){app.kill();await new Promise(r=>setTimeout(r,700));app=undefined;}}
const stable=s=>JSON.stringify([s.language,s.themeMode,s.accentColor,s.textSize,s.onboardingCompleted]);
try{
 const before=await start();
 originalUrl=(await page.evaluate(()=>window.mauiWebber.call('mauiWebber.getRemoteUrl',{}))).data.url;
 const fixture=`http://127.0.0.1:${server.address().port}/`;
 assert.equal((await page.evaluate(url=>window.mauiWebber.call('mauiWebber.setRemoteUrl',{url}),fixture)).ok,true);
 const result=await page.evaluate(()=>window.mauiWebber.call('mauiWebber.pullRemote',{}));
 assert.equal(result.ok,true,JSON.stringify(result)); // catches wrong-thread WebView2 mapping
 await page.waitForFunction(v=>document.querySelector('meta[name="pray-web-version"]')?.content===v && document.querySelector('#app')?.childElementCount>0,displayVersion,{timeout:30000});
 await page.screenshot({path:resolve(out,'applied.png')});
 console.log('PASS Windows update: new version actually rendered after pullRemote');
 let repeatedNavigations=0;
 const countNavigation=frame=>{if(frame===page.mainFrame())repeatedNavigations++;};
 page.on('framenavigated',countNavigation);
 assert.equal((await page.evaluate(()=>window.mauiWebber.call('mauiWebber.pullRemote',{}))).ok,true);
 await page.waitForTimeout(1000);
 page.off('framenavigated',countNavigation);
 assert.equal(repeatedNavigations,0,'Pulling an already displayed version must not flash/reload the WebView');
 await stop();await start();
 await page.waitForFunction(v=>document.querySelector('meta[name="pray-web-version"]')?.content===v && document.querySelector('#app')?.childElementCount>0,displayVersion,{timeout:30000});
 const after=(await page.evaluate(()=>window.mauiWebber.call('app.bootstrap',{}))).data.projections.shell;
 assert.equal(stable(after),stable(before),'Update/restart changed user-authored settings');
 assert.deepEqual(errors,[]);
 await page.screenshot({path:resolve(out,'restarted.png')});
 await writeFile(resolve(out,'result.json'),JSON.stringify({displayVersion,exe,errors,applied:true,restarted:true,settingsPreserved:true},null,2));
 console.log('PASS Windows cold restart: same executable, new interface, preserved settings');
}finally{
 if(page && originalUrl)await page.evaluate(url=>window.mauiWebber.call('mauiWebber.setRemoteUrl',{url}),originalUrl).catch(()=>{});
 await stop();await new Promise(r=>server.close(r));
}
