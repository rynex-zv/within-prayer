import {cp, mkdir, readFile, rename, writeFile} from 'node:fs/promises';
import {resolve, join} from 'node:path';
import {verifyLocalUpdateBundle} from './verify-local-update.mjs';

// Keep the currently published entry/manifest until every new asset has arrived.
// Retain older hashed assets so an already-open client can finish loading.
export async function publishWebBundle(source, target='dist') {
  source=resolve(source);target=resolve(target);
  if(source===target) throw new Error('Publication must use a separate staging directory');
  const manifest=JSON.parse(await readFile(join(source,'webber-manifest.json'),'utf8'));
  let published;
  try {published=JSON.parse(await readFile(join(target,'webber-manifest.json'),'utf8'));}
  catch(error){if(error.code!=='ENOENT')throw error;}
  const identity=bundle=>JSON.stringify([bundle.entry,bundle.contractVersion,bundle.cacheVersion,
    bundle.files.map(file=>[file.path,file.sha256]).sort((a,b)=>a[0].localeCompare(b[0]))]);
  if(published && published.version===manifest.version && identity(published)!==identity(manifest))
    throw new Error(`Web version ${manifest.version} was already published with different files. Allocate a new release number.`);
  if(published && Number(manifest.version)<Number(published.version))
    throw new Error('Cannot publish an older web release over the current release.');
  // A site built for a folder (GitHub Pages: PRAY_SITE_BASE=/within-prayer/) is a website only: the apps update from
  // the root site, and their installed updater turns "/assets/" links into file links, which "/within-prayer/assets/"
  // cannot survive. So only a root build is checked as an app update.
  const folderSite=String(process.env.PRAY_SITE_BASE ?? '/').replace(/^\/+|\/+$/g,'')!=='';
  if(!folderSite) await verifyLocalUpdateBundle(source);
  await mkdir(target,{recursive:true});
  for(const file of manifest.files){
    if(file.path==='index.html') continue;
    await mkdir(resolve(target,file.path,'..'),{recursive:true});
    await cp(resolve(source,file.path),resolve(target,file.path));
  }
  // On-demand assets and server-only files stay outside the update manifest.
  for(const path of ['downloads','adhan','privacy.html','robots.txt','sitemap.xml','web.config','assets/web.config','wasm/_framework/web.config','pray-sw.js']) {
    try {await cp(join(source,path),join(target,path),{recursive:true});}
    catch(e){if(e.code!=='ENOENT')throw e;}
  }
  for(const name of ['index.html','webber-manifest.json','version.web.info','version.web.json']) {
    const temporary=join(target,name+'.publishing');
    await writeFile(temporary,await readFile(join(source,name)));
    await rename(temporary,join(target,name));
  }
  console.log(folderSite ? 'Published website (folder build, not an app update)' : 'Published verified native-compatible web update',manifest.displayVersion);
}
