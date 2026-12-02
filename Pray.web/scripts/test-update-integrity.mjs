import assert from 'node:assert/strict';
import {mkdtemp,mkdir,cp,readFile,writeFile,rm} from 'node:fs/promises';
import {tmpdir} from 'node:os';
import {resolve,relative,isAbsolute} from 'node:path';
import {execFileSync} from 'node:child_process';
import {createHash} from 'node:crypto';
import {publishWebBundle} from './publish-web-bundle.mjs';
const root=await mkdtemp(resolve(tmpdir(),'pray-update-integrity-'));
try {
 for(const path of ['scripts','dist','src/generated','published'])await mkdir(resolve(root,path),{recursive:true});
 await cp('scripts/generate-manifest.mjs',resolve(root,'scripts/generate-manifest.mjs'));
 await writeFile(resolve(root,'dist/index.html'),'<!doctype html><html><head></head><body>test</body></html>');
 await writeFile(resolve(root,'dist/pray-sw.js'),'previous generated service worker');
 await writeFile(resolve(root,'release.web.json'),JSON.stringify({cacheEpoch:3}));
 await writeFile(resolve(root,'src/generated/core-contract.json'),JSON.stringify({schemaVersion:7}));
 for(let pass=0;pass<2;pass++) {
   execFileSync(process.execPath,[resolve(root,'scripts/generate-manifest.mjs')],{cwd:root,env:{...process.env,PRAY_WEB_BUILD_VERSION:'123',PRAY_WEB_DIST_DIR:'dist'}});
   const manifest=JSON.parse(await readFile(resolve(root,'dist/webber-manifest.json'),'utf8'));
   assert.ok(!manifest.files.some(f=>f.path==='pray-sw.js'),'Generated service worker must never hash its previous self');
   for(const f of manifest.files)assert.equal(createHash('sha256').update(await readFile(resolve(root,'dist',f.path))).digest('hex'),f.sha256);
 }
 console.log('PASS regenerate manifest twice: every downloaded asset hash remains correct');
 await writeFile(resolve(root,'published/index.html'),'working previous release');
 const collision=JSON.parse(await readFile(resolve(root,'dist/webber-manifest.json'),'utf8'));
 collision.files[0].sha256='different-published-file';
 await writeFile(resolve(root,'published/webber-manifest.json'),JSON.stringify(collision));
 await assert.rejects(publishWebBundle(resolve(root,'dist'),resolve(root,'published')),/already published with different files/);
 assert.equal(await readFile(resolve(root,'published/index.html'),'utf8'),'working previous release');
 await rm(resolve(root,'published/webber-manifest.json'));
 console.log('PASS release number cannot be reused for different published files');
 await writeFile(resolve(root,'dist/index.html'),'corrupted download');
 await assert.rejects(publishWebBundle(resolve(root,'dist'),resolve(root,'published')),/Update manifest hash must match index.html/);
 assert.equal(await readFile(resolve(root,'published/index.html'),'utf8'),'working previous release');
 console.log('PASS corrupt update is rejected before touching the published release');
} finally {
 const path=relative(resolve(tmpdir()),root);assert.ok(path && !path.startsWith('..') && !isAbsolute(path));
 await rm(root,{recursive:true,force:true});
}
