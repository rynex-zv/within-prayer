import {cp, mkdir, readFile, rename, writeFile} from 'node:fs/promises';
import {resolve, join} from 'node:path';
import {verifyLocalUpdateBundle} from './verify-local-update.mjs';

// Keep the currently published entry/manifest until every new asset has arrived.
// Retain older hashed assets so an already-open client can finish loading.
export async function publishWebBundle(source, target='dist') {
  source=resolve(source);target=resolve(target);
  if(source===target) throw new Error('Publication must use a separate staging directory');
  await verifyLocalUpdateBundle(source);
  const manifest=JSON.parse(await readFile(join(source,'webber-manifest.json'),'utf8'));
  await mkdir(target,{recursive:true});
  for(const file of manifest.files){
    if(file.path==='index.html') continue;
    await mkdir(resolve(target,file.path,'..'),{recursive:true});
    await cp(resolve(source,file.path),resolve(target,file.path));
  }
  // On-demand assets stay outside the update manifest.
  for(const path of ['downloads','adhan','web.config','assets/web.config','wasm/_framework/web.config','pray-sw.js']) {
    try {await cp(join(source,path),join(target,path),{recursive:true});}
    catch(e){if(e.code!=='ENOENT')throw e;}
  }
  for(const name of ['index.html','webber-manifest.json','version.web.info','version.web.json']) {
    const temporary=join(target,name+'.publishing');
    await writeFile(temporary,await readFile(join(source,name)));
    await rename(temporary,join(target,name));
  }
  console.log('Published verified native-compatible web update',manifest.displayVersion);
}
