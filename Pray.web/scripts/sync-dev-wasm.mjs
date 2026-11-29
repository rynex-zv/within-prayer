// Keeps Pray.web/wasm (served by the Vite dev server) on the SAME Core build as production and native.
// Republishes PrayAdFree.WebBridge only when Core/WebBridge sources are newer than the last publish,
// then mirrors the publish output (removing stale hashed files from older builds).
import { spawnSync } from 'node:child_process';
import { cp, mkdir, readdir, rm, stat } from 'node:fs/promises';
import { join, resolve } from 'node:path';

const webRoot = process.cwd();
const repoRoot = resolve(webRoot, '..');
const publishFramework = resolve(repoRoot, 'PrayAdFree.WebBridge', 'bin', 'Release', 'net10.0', 'publish', 'wwwroot', '_framework');
const devFramework = resolve(webRoot, 'wasm', '_framework');
// Core also embeds the i18n files that live in the MAUI project (see PrayAdFree.Core.csproj).
const sourceRoots = [
  resolve(repoRoot, 'PrayAdFree.Core'),
  resolve(repoRoot, 'PrayAdFree.WebBridge'),
  resolve(repoRoot, 'PrayAdFree', 'Resources', 'Raw', 'i18n'),
];

if (String(process.env.PRAY_WEB_SKIP_DOTNET ?? '') === '1') {
  console.log('[sync-dev-wasm] PRAY_WEB_SKIP_DOTNET=1, leaving wasm/ untouched');
  process.exit(0);
}

async function newestSourceMtime(directory) {
  let newest = 0;
  for (const entry of await readdir(directory, { withFileTypes: true })) {
    if (entry.name === 'bin' || entry.name === 'obj') continue;
    const path = join(directory, entry.name);
    if (entry.isDirectory()) newest = Math.max(newest, await newestSourceMtime(path));
    else if (/\.(cs|csproj|json|js|cof)$/i.test(entry.name)) newest = Math.max(newest, (await stat(path)).mtimeMs);
  }
  return newest;
}

async function publishedCoreMtime() {
  try {
    const files = await readdir(publishFramework);
    const core = files.find((name) => /^PrayAdFree\.Core\.[^.]+\.wasm$/.test(name));
    return core ? (await stat(join(publishFramework, core))).mtimeMs : 0;
  } catch {
    return 0;
  }
}

const sourceMtime = Math.max(...(await Promise.all(sourceRoots.map(newestSourceMtime))));
if ((await publishedCoreMtime()) < sourceMtime) {
  console.log('[sync-dev-wasm] Core changed since last publish; publishing PrayAdFree.WebBridge (Release)…');
  const result = spawnSync('dotnet', ['publish', resolve(repoRoot, 'PrayAdFree.WebBridge', 'PrayAdFree.WebBridge.csproj'), '-c', 'Release', '--nologo'], {
    stdio: 'inherit',
    shell: false,
  });
  if (result.status !== 0) {
    console.error('[sync-dev-wasm] dotnet publish failed; dev would run a stale Core, aborting.');
    process.exit(result.status ?? 1);
  }
}

await rm(devFramework, { recursive: true, force: true });
await mkdir(devFramework, { recursive: true });
await cp(publishFramework, devFramework, { recursive: true });
console.log('[sync-dev-wasm] wasm/_framework mirrors the current WebBridge publish');
