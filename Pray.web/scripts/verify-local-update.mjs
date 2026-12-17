import assert from 'node:assert/strict';
import {existsSync} from 'node:fs';
import {readFile, writeFile, rm} from 'node:fs/promises';
import {resolve} from 'node:path';
import {pathToFileURL} from 'node:url';
import {chromium} from 'playwright-core';
import {createServer} from 'node:http';
import {createHash} from 'node:crypto';
function installLegacyArabicBackend(){
  window.mauiWebberNative={postMessage(){}};
  window.mauiWebber={call:async(method)=>{
    if(method==='mauiWebber.getRemoteUrl' && window.__testUpdateBase) return {ok:true,data:{url:window.__testUpdateBase}};
    if(method.startsWith('calendar.')) {
      window.__lastCalendarMethod=method;
      return {ok:true,data:{selectedMonth:'يناير 2026',selectedMonthValue:'2026-01',monthName:'يناير',yearNumber:2026,monthNumber:1,hijriMonthLabel:'رجب 1447',statusMessage:'',days:[{
        sourceDate:'2026-01-01',weekday:4,dayNumber:1,date:'1 يناير 2026',hijri:'12 رجب 1447',hijriDay:12,hijriMonth:7,hijriMonthName:'رجب',hijriYear:1447,
        fajr:'06:00',sunrise:'08:00',dhuhr:'12:00',asr:'14:00',maghrib:'16:00',isha:'18:00',isToday:true
      }]}};
    }
    return method==='app.bootstrap'?{ok:true,data:{
    contractVersion:7,persistenceSchemaVersion:1,revisions:{global:0,domains:{},eventSequence:0},startup:{route:'/settings'},
    projections:{shell:{language:'ar',isRtl:true,themeMode:'light',onboardingCompleted:true,languages:[],
      languageObject:{code:'ar',direction:'rtl',labels:{today:'اليوم',homeScreen:'Home screen'},updatedAt:1}},capabilities:{automation:false}}
    }}:{ok:false,error:'Old native backend does not implement this optional operation'};
  }};
}
export async function verifyLocalUpdateBundle(dist){
  const manifest=JSON.parse(await readFile(resolve(dist,'webber-manifest.json'),'utf8'));
  for(const file of manifest.files){
    const bytes=await readFile(resolve(dist,file.path));
    assert.equal(createHash('sha256').update(bytes).digest('hex'),file.sha256,`Update manifest hash must match ${file.path}`);
  }
  const executablePath=process.env.PRAY_BROWSER_PATH || [
    'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
    'C:/Program Files/Google/Chrome/Application/chrome.exe',chromium.executablePath()
  ].find(existsSync);
  assert.ok(executablePath,'A Chromium browser is required to validate native web updates. Set PRAY_BROWSER_PATH.');
  const browser=await chromium.launch({executablePath,headless:true,args:['--allow-file-access-from-files']});
  const nativeEntry=resolve(dist,`.native-update-check-${process.pid}.html`);
  let server;
  try {
    // Reproduce the installed updater's HTML rewrite. Rewriting HTML alone
    // cannot repair absolute paths embedded inside Vite's lazy-import helper.
    // Installed apps open the manifest's entry (app.html in a folder build such as GitHub Pages, else index.html).
    const entry=manifest.entry||'index.html';
    const html=(await readFile(resolve(dist,entry),'utf8'))
      .replaceAll('src="/','src="').replaceAll('href="/','href="')
      .replaceAll("src='/","src='").replaceAll("href='/","href='");
    await writeFile(nativeEntry,html);
    const page=await browser.newPage();
    const failures=[];
    page.on('requestfailed',r=>{if(/\.(css|js|woff2?)(?:\?|$)/.test(r.url())) failures.push(r.url()+' '+r.failure()?.errorText);});
    page.on('console',m=>{if(m.type()==='error' && /loader failed|preload|ERR_FILE_NOT_FOUND/.test(m.text())) failures.push(m.text());});
    await page.addInitScript(installLegacyArabicBackend);
    await page.goto(pathToFileURL(nativeEntry).href+'#/settings',{waitUntil:'load'});
    await page.waitForFunction(()=>document.querySelector('#app')?.childElementCount>0,null,{timeout:15000}).catch(()=>{});
    assert.deepEqual(failures,[],'Published assets must load from a downloaded file:// update');
    assert.ok(await page.locator('#app').evaluate(e=>e.childElementCount>0),'Application module must render from the local update');
    assert.ok(await page.evaluate(()=>[...document.styleSheets].some(s=>s.href?.includes('/assets/main-'))),'Lazy-loaded application CSS must load from the local update');
    await page.getByText('اللغة والمظهر',{exact:true}).waitFor();
    assert.ok(!(await page.locator('#app').innerText()).includes('Home screen'),'Old Arabic backend must not force new UI labels into English');
    const recovery=await browser.newPage();
    await recovery.addInitScript(()=>{
      window.mauiWebber={call:async(method)=>{window.__recoveryMethod=method;return {ok:true};}};
    });
    await recovery.route('**/assets/main*.css',r=>r.abort());
    await recovery.goto(pathToFileURL(nativeEntry).href,{waitUntil:'load'});
    await recovery.locator('#pray-boot[data-visible="true"][data-state="failed"]').waitFor();
    await recovery.locator('#pray-boot-retry').click();
    assert.equal(await recovery.evaluate(()=>window.__recoveryMethod),'mauiWebber.pullRemote','Native recovery must pull a new interface without replacing the APK or clearing settings');
    // Older Windows apps serve their downloaded slot through this virtual host.
    const windowsContext=await browser.newContext({serviceWorkers:'block'});
    await windowsContext.addInitScript(()=>{window.__testUpdateBase='https://native-updates.test/';});
    let updateChecks=0;
    // Always newer than the bundle under test (a fixed number stops working once releases pass it).
    const newer=String(Number(manifest.version)+1);
    assert.ok(Number(newer)>1,'The update manifest must carry a numeric version');
    await windowsContext.route('https://native-updates.test/webber-manifest.json**',async route=>{
      updateChecks++;await route.fulfill({json:{version:newer,displayVersion:`0.0.3.${newer}`},headers:{'Access-Control-Allow-Origin':'*'}});
    });
    await windowsContext.addInitScript({content:`setTimeout(${installLegacyArabicBackend.toString()}, 3000);`});
    await windowsContext.route('https://app.prayadfree.local/**',async route=>{
      const path=new URL(route.request().url()).pathname.slice(1)||entry;
      try {await route.fulfill({body:await readFile(resolve(dist,path)),contentType:path.endsWith('.js')?'text/javascript':path.endsWith('.css')?'text/css':path.endsWith('.html')?'text/html':'application/octet-stream'});}
      catch{await route.fulfill({status:404,body:''});}
    });
    const windowsPage=await windowsContext.newPage();
    const windowsErrors=[];
    windowsPage.on('pageerror',e=>windowsErrors.push(e.message));
    windowsPage.on('requestfailed',r=>{if(/\/assets\//.test(r.url()))windowsErrors.push(r.url());});
    await windowsPage.goto(`https://app.prayadfree.local/${entry}`,{waitUntil:'load'});
    await windowsPage.waitForFunction(()=>document.querySelector('#app')?.childElementCount>0,null,{timeout:15000});
    assert.deepEqual(windowsErrors,[],'Old Windows virtual-host updates must render');
    await windowsPage.waitForFunction(()=>document.documentElement.lang==='ar',null,{timeout:15000});
    assert.ok(!(await windowsPage.locator('#app').innerText()).includes('404'),'Windows cold start must select hash routing before the native bridge arrives');
    await windowsPage.locator('[data-selector-name="side-tab:settings"]').click();
    await windowsPage.getByText('اللغة والمظهر',{exact:true}).waitFor();
    // Home is edited in place now (Home's Edit button); open the editor at its address.
    await windowsPage.evaluate(()=>{location.hash='#/?edit=true';});
    await windowsPage.locator('[data-selector-name="feature:unavailable"]').waitFor();
    assert.ok((await windowsPage.locator('[data-selector-name="feature:unavailable"]').innerText()).includes('غير مدعومة'));
    assert.equal(await windowsPage.locator('.animate-pulse:visible').count(),0,'Unsupported Home backend must not leave a loading skeleton');
    await windowsPage.getByRole('button',{name:'التقويم',exact:true}).click();
    await windowsPage.locator('[data-selector-name="calendar:day:2026-01-01"]').waitFor();
    await windowsPage.locator('[data-selector-name="calendar:next"]').click();
    assert.equal(await windowsPage.evaluate(()=>window.__lastCalendarMethod),'calendar.nextMonth');
    assert.deepEqual(windowsErrors,[],'Calendar must render and navigate with the installed monthly snapshot');
    await windowsPage.locator('[data-selector-name="side-tab:settings"] [data-selector-name="update:badge"]').waitFor();
    assert.ok(updateChecks>0,'Installed host must check for updates without opening About or pulling manually');
    await windowsPage.setViewportSize({width:430,height:932});
    await windowsPage.locator('[data-selector-name="tab:settings"] [data-selector-name="update:badge"]').waitFor();
    if(process.env.PRAY_UPDATE_EVIDENCE) await windowsPage.screenshot({path:resolve(process.env.PRAY_UPDATE_EVIDENCE,'mobile-update-badge.png')});
    await windowsPage.evaluate((version)=>{
      document.querySelector('meta[name="pray-web-version"]').content=`0.0.3.${version}`;
      document.dispatchEvent(new Event('visibilitychange'));
    },newer);
    await windowsPage.waitForFunction(()=>!document.querySelector('[data-selector-name="update:badge"]'));
    assert.ok(updateChecks>1,'Resume must recheck and clear the badge after the new document is running');
    // Relative Vite assets must also work when a browser opens a nested route, in the folder the site is built for
    // (index.html links <folder>assets/: "/" on the root site, "/within-prayer/" on GitHub Pages).
    const siteBase=(await readFile(resolve(dist,'index.html'),'utf8')).match(/src=["'](\/[^"']*?)assets\//)?.[1]??'/';
    server=createServer(async(req,res)=>{
      try {
        const requested=new URL(req.url,'http://localhost').pathname;
        const path=requested.startsWith(siteBase)?`/${requested.slice(siteBase.length)}`:requested;
        const asset=/\.[a-z0-9]+$/i.test(path)?path.slice(1):'index.html';
        const mime=asset.endsWith('.js')?'text/javascript':asset.endsWith('.css')?'text/css':asset.endsWith('.html')?'text/html':asset.endsWith('.wasm')?'application/wasm':'application/octet-stream';
        res.setHeader('Content-Type',mime);res.end(await readFile(resolve(dist,asset)));
      }catch{res.statusCode=404;res.end();}
    });
    await new Promise(resolve=>server.listen(0,'127.0.0.1',resolve));
    const context=await browser.newContext({serviceWorkers:'block'});
    const web=await context.newPage();
    const webErrors=[];
    web.on('pageerror',e=>webErrors.push(e.message));
    web.on('requestfailed',r=>{if(/\/assets\//.test(r.url()))webErrors.push(r.url());});
    await web.goto(`http://127.0.0.1:${server.address().port}${siteBase}settings/about`,{waitUntil:'load'});
    await web.waitForFunction(()=>document.querySelector('#app')?.childElementCount>0,null,{timeout:60000});
    assert.deepEqual(webErrors,[],'Browser deep-link startup must load assets and render');
    await web.waitForFunction(()=>window.prayerCompanion?.isReady(),null,{timeout:60000});
    await web.evaluate(()=>window.prayerCompanion.call('onboarding.complete',{}));
    // Let the onboarding startup intent finish before navigating to the editor.
    await web.reload({waitUntil:'load'});
    await web.waitForFunction(()=>window.prayerCompanion?.isReady() && window.prayerCompanion.currentRoute()!=='/onboarding',null,{timeout:60000});
    assert.equal(await web.evaluate(()=>window.prayerCompanion.navigate('/settings/home')),true,'Home route must be available to application navigation');
    await web.locator('[data-selector-name="settings:home"]').waitFor({timeout:20000}).catch(async error=>{
      console.error('Home runtime diagnostics',await web.evaluate(()=>({url:location.href,text:document.body.innerText,ready:window.prayerCompanion?.isReady()})),webErrors);
      throw error;
    });
    assert.equal(await web.locator('[data-selector-name="feature:unavailable"]').count(),0,'Supported Home backend must render the editor');
    assert.equal(await web.locator('.animate-pulse:visible').count(),0,'Supported Home backend must finish loading');
    assert.deepEqual(webErrors,[],'Home editor must render without runtime errors');
    console.log('PASS published bundle: file:// assets, old Windows virtual host, unsupported/supported Home, failed-load recovery, and browser deep links');
  } finally {await browser.close();if(server)await new Promise(resolve=>server.close(resolve));await rm(nativeEntry,{force:true});}
}
if(process.argv[1] && import.meta.url===pathToFileURL(resolve(process.argv[1])).href){
  await verifyLocalUpdateBundle(process.argv[2]||'dist');
}
