// Real-device regression: downloaded private-file startup, repeated update,
// process death, resume and Home settings. Never clears application data.
import assert from 'node:assert/strict';
import {execFileSync} from 'node:child_process';
import {readFile,mkdir,writeFile} from 'node:fs/promises';
import {resolve} from 'node:path';
import {createHash} from 'node:crypto';
import {createServer} from 'node:http';
import {chromium} from 'playwright-core';
assert.ok(process.env.ANDROID_SERIAL,'Set ANDROID_SERIAL to the explicitly selected device');
assert.equal(process.env.PRAY_ANDROID_ALLOW_RESTARTS,'1','This test closes and opens the selected phone app 5 times. Set PRAY_ANDROID_ALLOW_RESTARTS=1 only on a device available for lifecycle testing.');
const adb=(...args)=>execFileSync('adb',args,{encoding:'utf8'}).trim();
const pkg='com.rynex.prayercompanion',port=9945,fixturePort=4487;
const out=resolve('../artifacts/mobile-stability-2026-12-02');
await mkdir(out,{recursive:true});
const dist=resolve(process.env.PRAY_UPDATE_TEST_DIST||'.lovable-dist');
const manifest=JSON.parse(await readFile(resolve(dist,'webber-manifest.json'),'utf8'));
manifest.version=String(Number(manifest.version)+1);
const sourceHtml=await readFile(resolve(dist,'index.html'),'utf8');
let version,html;
function prepareVersion(build){
 manifest.version=String(build);version=`0.0.3.${manifest.version}`;
 manifest.displayVersion=version;manifest.cacheVersion=version;
 html=sourceHtml.replace(/(<meta name="pray-web-version" content=")[^"]+/,`$1${version}`);
 manifest.files.find(f=>f.path==='index.html').sha256=createHash('sha256').update(html).digest('hex');
}
prepareVersion(Number(manifest.version));
const server=createServer(async(req,res)=>{try{
 const p=new URL(req.url,'http://localhost').pathname.slice(1);
 res.setHeader('Content-Type',p.endsWith('.js')?'text/javascript':p.endsWith('.css')?'text/css':p.endsWith('.html')?'text/html':p.endsWith('.json')?'application/json':'application/octet-stream');
 res.end(p==='webber-manifest.json'?JSON.stringify(manifest):p==='index.html'?html:await readFile(resolve(dist,p)));
}catch{res.statusCode=404;res.end();}});
await new Promise(r=>server.listen(fixturePort,'127.0.0.1',r));
adb('reverse',`tcp:${fixturePort}`,`tcp:${fixturePort}`);
const activity=adb('shell','cmd','package','resolve-activity','--brief',pkg).split('\n').at(-1).trim();
let browser,page,originalUrl;
const installed=adb('shell','dumpsys','package',pkg).match(/versionName=([^\s]+)/)?.[1];
const result={version,installed,coldStarts:[],errors:[]};
const delay=ms=>new Promise(r=>setTimeout(r,ms));
async function connect(){
 for(let i=0;i<60;i++){
  try{
   const pid=adb('shell','pidof',pkg).split(' ')[0];
   adb('forward',`tcp:${port}`,`localabstract:webview_devtools_remote_${pid}`);
   browser=await chromium.connectOverCDP(`http://127.0.0.1:${port}`,{timeout:1000});
   page=browser.contexts().flatMap(c=>c.pages())[0];
   if(page)return;
   await browser.close();
  }catch{}
  await delay(500);
 }
 throw Error('Android WebView debugging endpoint did not become available');
}
async function healthy(expected){
 await page.waitForFunction(()=>window.mauiWebber && document.querySelector('#app')?.childElementCount>0,null,{timeout:30000});
 await page.waitForFunction(()=>window.prayerCompanion?.isReady(),null,{timeout:30000});
 const screen=await page.evaluate(()=>({url:location.href,text:document.body.innerText,version:document.querySelector('meta[name="pray-web-version"]')?.content}));
 assert.ok(!/chrome-error:/.test(screen.url)&&!/ERR_ACCESS_DENIED|Webpage not available/.test(screen.text),'Android denied the downloaded interface');
 if(expected)assert.equal(screen.version,expected);
 return screen;
}
try{
 // Refuse the real user's repository/updater. Fixtures belong to an isolated
 // automation build; they must never occupy a production release number there.
 await connect();const initial=await healthy();
 const bootstrap=await page.evaluate(()=>window.mauiWebber.call('app.bootstrap',{}));
 assert.equal(bootstrap.data?.projections?.capabilities?.automation,true,'Refusing to apply test fixtures to a non-automation phone app');
 const currentBuild=Number(initial.version?.split('.').at(-1));
 assert.ok(Number.isFinite(currentBuild),'The current interface must expose a build number');
 prepareVersion(Math.max(Number(manifest.version),currentBuild+1));result.version=version;
 originalUrl=(await page.evaluate(()=>window.mauiWebber.call('mauiWebber.getRemoteUrl',{}))).data.url;
 const settingsBefore=await page.evaluate(()=>window.mauiWebber.call('home.export',{}));
 assert.equal(settingsBefore.ok,true,JSON.stringify(settingsBefore));
 assert.equal((await page.evaluate(url=>window.mauiWebber.call('mauiWebber.setRemoteUrl',{url}),`http://127.0.0.1:${fixturePort}/`)).ok,true);
 assert.equal((await page.evaluate(()=>window.mauiWebber.call('mauiWebber.pullRemote',{}))).ok,true);
 await page.waitForFunction(v=>document.querySelector('meta[name="pray-web-version"]')?.content===v,version,{timeout:30000});
 await healthy(version);await delay(2000);
 // Hash-route changes are normal app navigation, not a document reload.
 let navigations=0;const count=()=>{navigations++;};page.on('load',count);
 for(let i=0;i<3;i++){assert.equal((await page.evaluate(()=>window.mauiWebber.call('mauiWebber.pullRemote',{}))).ok,true);await delay(750);}
 await delay(10000);page.off('load',count);
 assert.equal(navigations,0,'Same-version updates flashed/reloaded the running interface');result.sameVersionNavigations=navigations;
 for(let i=1;i<=5;i++){
  await browser.close();browser=undefined;
  adb('shell','am','force-stop',pkg);adb('shell','am','start','-n',activity);
  await connect();const screen=await healthy(version);
  assert.ok(screen.url.includes('/active/index.html'),'Cold-start proof must use the downloaded private file');
  result.coldStarts.push({attempt:i,url:screen.url,version:screen.version});
  await page.screenshot({path:resolve(out,`cold-start-${i}.png`)});
  console.log(`PASS Android private-file cold start ${i}/5`);
 }
 assert.equal(await page.evaluate(()=>window.prayerCompanion.navigate('/settings/home')),true,'Home settings route must be available to native navigation');
 await page.locator('[data-selector-name="settings:home"]').waitFor({timeout:20000});
 assert.equal(await page.locator('[data-selector-name="feature:unavailable"]').count(),0);
 result.homeSettings=true;
 await page.screenshot({path:resolve(out,'home-settings.png')});
 const settingsAfter=await page.evaluate(()=>window.mauiWebber.call('home.export',{}));
 assert.equal(settingsAfter.data.json,settingsBefore.data.json,'Update/restarts changed Home settings');
 navigations=0;page.on('load',count);
 adb('shell','input','keyevent','KEYCODE_HOME');await delay(1500);adb('shell','am','start','-n',activity);await delay(15000);
 page.off('load',count);assert.equal(navigations,0,'Resume/idle unexpectedly reloaded the interface');result.resumeNavigations=navigations;
 assert.equal(adb('shell','dumpsys','package',pkg).match(/versionName=([^\s]+)/)?.[1],installed,'The lifecycle test must never change the installed APK');
 result.passed=true;console.log('PASS Android update, 5 cold starts, Home settings, same-version pulls and resume without flashing');
}catch(e){result.errors.push(e.stack||e.message);process.exitCode=1;console.error(e);await page?.screenshot({path:resolve(out,'failure.png')}).catch(()=>{});}
finally{
 if(originalUrl&&page)await page.evaluate(url=>window.mauiWebber.call('mauiWebber.setRemoteUrl',{url}),originalUrl).catch(()=>{});
 await writeFile(resolve(out,'android-stability.json'),JSON.stringify(result,null,2));
 if(browser)await browser.close();server.close();adb('reverse','--remove',`tcp:${fixturePort}`);
}
