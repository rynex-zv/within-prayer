import { spawn } from 'node:child_process';
import { cp, mkdir, readFile, rm, writeFile } from 'node:fs/promises';
import { rmSync, statSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { publishWebBundle } from './publish-web-bundle.mjs';
import { writePrivacyPage } from './write-privacy-page.mjs';

const args = new Set(process.argv.slice(2));
const phone = args.has('--phone');
const stageOnly = args.has('--stage-only');
// --love: Lovable-managed build. Skips native manifest and MAUI asset sync;
// emits to Pray.web/.lovable-dist (gitignored) so it doesn't
// clash with the local dist/ used by the desktop/phone shells.
const love = args.has('--love') || args.has('-love');
const devMode = args.has('--dev');
const skipDotnet = String(process.env.PRAY_WEB_SKIP_DOTNET ?? "") == "1";
// IIS serves dist directly. Build elsewhere so failed builds cannot replace
// the live bundle, then validate file-hosted native loading before publication.
const distDir = love ? '.lovable-dist' : phone ? 'dist-phone' : '.web-staging';
const outDir = `../${distDir}`;

// MSBuild runs this script once per Android runtime identifier, in parallel, and every run writes the same
// output folder: one run's emptyOutDir deleted the other's files mid-build (EBUSY / "did not discover any
// CSS"). Serialize runs per output folder; a run that had to wait reuses the output finished meanwhile.
const buildStartedAt = Date.now();
const buildLockPath = resolve(process.cwd(), `.${distDir.replace(/^\./, '')}.build.lock`);
const buildStampPath = resolve(process.cwd(), distDir, '.build-complete');
let waitedForParallelBuild = false;
for (;;) {
  try {
    writeFileSync(buildLockPath, String(process.pid), { flag: 'wx' });
    break;
  } catch (error) {
    if (error.code !== 'EEXIST') throw error;
    try {
      if (Date.now() - statSync(buildLockPath).mtimeMs > 10 * 60_000) rmSync(buildLockPath, { force: true });
    } catch {
      // The lock disappeared between attempts; retry.
    }
    waitedForParallelBuild = true;
    await new Promise((done) => setTimeout(done, 500));
  }
}
process.on('exit', () => rmSync(buildLockPath, { force: true }));
if (waitedForParallelBuild) {
  let completedAt = 0;
  try {
    completedAt = statSync(buildStampPath).mtimeMs;
  } catch {
    completedAt = 0;
  }
  if (completedAt >= buildStartedAt) {
    console.log(`[build] ${distDir} was just built by a parallel run with the same inputs; reusing it.`);
    process.exit(0);
  }
}

// Bridge tracing (console forwarding + per-call traces to native) costs extra round trips on every call:
// opt-in only (PRAY_BRIDGE_TRACE=true), so even automation builds measure the production bridge.
const bridgeTrace = process.env.PRAY_BRIDGE_TRACE === 'true';
const phoneBridgeBootstrap = `<script>
(function(){
  if (window.mauiWebber) return;
  var appendJSlog = ${bridgeTrace ? 'true' : 'false'};
  window.__prayBridgeTrace = appendJSlog;
  var callbacks = {};
  // MauiWebberPage may inject after this bootstrap. Publish the same guard and
  // listener identity so it augments this bridge instead of wrapping console
  // and resolving every native response a second time.
  window.__mauiWebberJsLogAttached = true;

  function normalizeLogArg(arg) {
    if (arg instanceof Error) {
      return { name: arg.name, message: arg.message, stack: arg.stack };
    }
    if (typeof arg === 'string' || typeof arg === 'number' || typeof arg === 'boolean' || arg == null) {
      return arg;
    }
    try {
      return JSON.parse(JSON.stringify(arg));
    } catch (_) {
      try { return String(arg); } catch (_) { return '[unserializable]'; }
    }
  }

  function appendJsLog(level, args) {
    if (!appendJSlog || !window.mauiWebber || typeof window.mauiWebber.call !== 'function') return;
    try {
      window.mauiWebber.call('mauiWebber.trace', {
        name: 'console.' + level,
        level: level,
        args: Array.prototype.slice.call(args || []).map(normalizeLogArg),
        location: String(window.location && window.location.href || ''),
        at: performance.now()
      });
    } catch (_) {
    }
  }

  ['debug', 'log', 'info', 'warn', 'error'].forEach(function(level) {
    var original = console[level];
    console[level] = function() {
      if (typeof original === 'function') {
        original.apply(console, arguments);
      }
      appendJsLog(level, arguments);
    };
  });

  window.addEventListener('error', function(event) {
    appendJsLog('error', [{
      message: event.message,
      source: event.filename,
      line: event.lineno,
      column: event.colno,
      error: normalizeLogArg(event.error)
    }]);
  });

  window.addEventListener('unhandledrejection', function(event) {
    appendJsLog('error', [{
      message: 'Unhandled promise rejection',
      reason: normalizeLogArg(event.reason)
    }]);
  });

  // Android: the host hands over a MessagePort after each page load; replies then arrive as messages instead of
  // evaluated script. Confirming the port switches the host over; without it the host keeps the script path.
  window.addEventListener('message', function(event) {
    if (event.data !== 'mauiwebber:port' || !event.ports || !event.ports[0]) return;
    var port = event.ports[0];
    port.onmessage = receiveResponse;
    window.__mauiWebberPort = port;
    port.postMessage('mauiwebber:port-ready');
  });

  function receiveResponse(message) {
    var data = message && message.data;
    if (typeof data === 'string') {
      try { data = JSON.parse(data); } catch (_) { return; }
    }

    if (!data || data.__mauiWebberResponse !== true) return;
    window.__lastNativeResponse = data;
    window.mauiWebber.__resolve(data.id, data.response);
  }

  function sendMessage(message) {
    var request = encodeURIComponent(JSON.stringify(message));
    if (window.mauiWebberNative && typeof window.mauiWebberNative.postMessage === 'function') {
      window.mauiWebberNative.postMessage(JSON.stringify(message));
      return;
    }

    if (window.chrome && window.chrome.webview && typeof window.chrome.webview.postMessage === 'function') {
      window.chrome.webview.postMessage(JSON.stringify(message));
      return;
    }

    var frame = document.createElement('iframe');
    frame.style.display = 'none';
    frame.src = 'https://mauiwebber.local/rpc/' + request;
    document.documentElement.appendChild(frame);
    setTimeout(function() {
      if (frame.parentNode) frame.parentNode.removeChild(frame);
    }, 1000);
  }

  function traceBridgeResolve(id, found, pendingBefore, pendingAfter) {
    if (!appendJSlog || (typeof id === 'string' && id.indexOf('trace-') === 0)) return;
    sendMessage({
      id: 'trace-' + Date.now().toString(36) + Math.random().toString(36).slice(2),
      method: 'mauiWebber.trace',
      payload: {
        name: 'bridge.resolve',
        id: id,
        found: found,
        pendingBefore: pendingBefore,
        pendingAfter: pendingAfter,
        at: performance.now()
      }
    });
  }

  window.mauiWebber = {
    call: function(method, payload) {
      var id = Date.now().toString(36) + Math.random().toString(36).slice(2);
      var message = { id: id, method: method, payload: payload || {} };
      if (method === 'mauiWebber.trace') {
        sendMessage(message);
        return Promise.resolve({ ok: true, data: { accepted: true } });
      }
      return new Promise(function(resolve) {
        callbacks[id] = resolve;
        sendMessage(message);
      });
    },
    __resolve: function(id, response) {
      var pendingBefore = Object.keys(callbacks).length;
      var callback = callbacks[id];
      if (callback) {
        delete callbacks[id];
        traceBridgeResolve(id, true, pendingBefore, Object.keys(callbacks).length);
        callback(response);
        return;
      }
      traceBridgeResolve(id, false, pendingBefore, Object.keys(callbacks).length);
    },
    __drain: function() {
      return '[]';
    },
    __debugPending: function() {
      return Object.keys(callbacks);
    },
    __nativeResponseListener: receiveResponse,
    __navigate: null,
    navigation: null
  };
  if (window.chrome && window.chrome.webview && typeof window.chrome.webview.addEventListener === 'function') {
    window.chrome.webview.addEventListener('message', receiveResponse);
  }
  window.dispatchEvent(new CustomEvent('mauiwebber:ready'));
})();
</script>`;

function run(command, commandArgs) {
  return new Promise((resolve, reject) => {
    const child = spawn(command, commandArgs, {
      cwd: process.cwd(),
      shell: false,
      stdio: 'inherit',
      env: {
        ...process.env,
        PRAY_WEB_TARGET: phone ? 'phone' : 'web',
        PRAY_WEB_OUTDIR: outDir,
        PRAY_WEB_DIST_DIR: distDir,
        VITE_PRAY_AUTOMATION: String(process.env.PRAY_AUTOMATION ?? 'false'),
        VITE_PRAY_AUTOMATION_WINDOWS: String(process.env.PRAY_AUTOMATION_WINDOWS ?? process.env.PRAY_AUTOMATION ?? 'false'),
        VITE_PRAY_AUTOMATION_ANDROID: String(process.env.PRAY_AUTOMATION_ANDROID ?? process.env.PRAY_AUTOMATION ?? 'false'),
        VITE_PRAY_AUTOMATION_WEB: String(process.env.PRAY_AUTOMATION_WEB ?? process.env.PRAY_AUTOMATION ?? 'false')
      }
    });

    child.on('exit', (code) => {
      if (code === 0) {
        resolve();
        return;
      }

      reject(new Error(`${command} ${commandArgs.join(' ')} failed with exit code ${code}`));
    });
  });
}

if (!phone && !skipDotnet) {
  await rm(resolve(process.cwd(), '..', 'WithinPrayer.WebBridge', 'bin', 'Release', 'net10.0', 'publish'), { recursive: true, force: true });
  await run('dotnet', ['publish', '../WithinPrayer.WebBridge/WithinPrayer.WebBridge.csproj', '-c', 'Release']);
}

const viteArgs = ['build'];
if (phone) viteArgs.push('--mode', 'phone');
else if (devMode) viteArgs.push('--mode', 'development');
await run(process.execPath, [resolve(process.cwd(), 'node_modules', 'vite', 'bin', 'vite.js'), ...viteArgs]);
await cp(resolve(process.cwd(), 'web.config'), resolve(process.cwd(), distDir, 'web.config'));
if (!phone) {
  // Keep the HTML entry rooted for browser deep links. Existing native hosts
  // rewrite these HTML URLs when downloading a bundle; Vite's lazy imports
  // remain module-relative, which that HTML-only native rewrite cannot fix.
  const entryPath = resolve(process.cwd(), distDir, 'index.html');
  const entryHtml = await readFile(entryPath, 'utf8');
  // PRAY_SITE_BASE: the folder the site is hosted in (GitHub Pages: /within-prayer/); the app finds it at run time
  // from this entry URL. Default: the domain root.
  const siteBase = `/${String(process.env.PRAY_SITE_BASE ?? '/').replace(/^\/+|\/+$/g, '')}/`.replace(/^\/\/$/, '/');
  await writeFile(entryPath, entryHtml.replace(/(src|href)=(["'])\.\/assets\//g, `$1=$2${siteBase}assets/`));
  const wasmPublishRoot = resolve(process.cwd(), '..', 'WithinPrayer.WebBridge', 'bin', 'Release', 'net10.0', 'publish', 'wwwroot', '_framework');
  const wasmDistRoot = resolve(process.cwd(), distDir, 'wasm', '_framework');
  await rm(resolve(process.cwd(), distDir, 'wasm'), { recursive: true, force: true });
  await cp(wasmPublishRoot, wasmDistRoot, { recursive: true });
  const immutableAssetsConfig = `<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <system.webServer>
    <staticContent>
      <clientCache cacheControlMode="UseMaxAge" cacheControlMaxAge="365.00:00:00" cacheControlCustom="public, immutable" />
    </staticContent>
  </system.webServer>
</configuration>
`;
  const frameworkCacheConfig = `<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <system.webServer>
    <staticContent>
      <clientCache cacheControlMode="UseMaxAge" cacheControlMaxAge="01:00:00" cacheControlCustom="public, must-revalidate" />
    </staticContent>
    <!-- A missing engine file is a real 404, never the app page with 200 (which the engine would try to run). -->
    <httpErrors>
      <remove statusCode="404" subStatusCode="-1" />
    </httpErrors>
  </system.webServer>
</configuration>
`;
  await mkdir(resolve(process.cwd(), distDir, 'assets'), { recursive: true });
  await writeFile(resolve(process.cwd(), distDir, 'assets', 'web.config'), immutableAssetsConfig, 'utf8');
  await writeFile(resolve(process.cwd(), distDir, 'wasm', '_framework', 'web.config'), frameworkCacheConfig, 'utf8');
}
if (phone) {
  // Keep the embedded file SET identical between normal and automation builds. MSBuild (notably the Windows App
  // SDK packaging step) snapshots the asset list before the frontend build runs; a chunk that only exists in one
  // mode broke the first build after switching modes (MSB3030 / XA2001). The stub is never loaded.
  const runnerChunk = resolve(process.cwd(), distDir, 'assets', 'chunk-runner.js');
  try {
    await readFile(runnerChunk);
  } catch {
    await writeFile(runnerChunk, '// Automation runner is not part of this build.\nexport {};\n', 'utf8');
  }

  const indexPath = resolve(process.cwd(), distDir, 'index.html');
  const html = await readFile(indexPath, 'utf8');
  const stylesheetPaths = new Set();
  let embeddedHtml = html
    .replace(/\s+crossorigin(?=[\s>])/g, '')
    .replace(/\s*<!--PRAY_WEB_BOOT_START-->[\s\S]*?<!--PRAY_WEB_BOOT_END-->\s*/g, '\n    ');

  embeddedHtml = embeddedHtml.replace(
    /<link\b(?=[^>]*\brel=["']stylesheet["'])(?=[^>]*\bhref=["']([^"']+)["'])[^>]*>/g,
    (_match, href) => {
      stylesheetPaths.add(href);
      return '';
    }
  );

  const scriptMatch = embeddedHtml.match(/<script\s+type="module"\s+src="([^"]+)"><\/script>/);
  if (scriptMatch) {
    const scriptPath = resolve(process.cwd(), distDir, scriptMatch[1].replace(/^\.\//, ''));
    const builtScript = await readFile(scriptPath, 'utf8');
    for (const cssMatch of builtScript.matchAll(/["']\.\/([^"']+\.css)["']/g)) {
      stylesheetPaths.add(`assets/${cssMatch[1]}`);
    }
    const phoneMainChunk = builtScript.match(/import\("\.\/(chunk-main[^"/]*\.js)"\)/)?.[1];
    const script = phoneMainChunk
      ? `import("./assets/${phoneMainChunk}");`
      : builtScript
        .replaceAll('import.meta.url', 'document.baseURI')
        .replace(/new URL\("([^"/][^"]+)",document\.baseURI\)/g, 'new URL("assets/$1",document.baseURI)')
        .replace(/import\("\.\/([^"/][^"]+\.js)"\)/g, 'import("./assets/$1")')
        .replaceAll('import.meta.env.MODE', JSON.stringify('phone'))
        .replaceAll('import.meta.env.VITE_BUILD_TARGET', JSON.stringify('phone'));
    embeddedHtml = embeddedHtml.replace(scriptMatch[0], '');
    embeddedHtml = embeddedHtml.replace(
      '</body>',
      () => `${phoneBridgeBootstrap}\n    <script type="module">${script.replaceAll('</script', '<\\/script')}</script>\n  </body>`
    );
  }

  if (stylesheetPaths.size === 0) {
    throw new Error('Phone build did not discover any CSS stylesheet dependencies.');
  }

  const styleTags = [];
  for (const stylesheetPath of stylesheetPaths) {
    const normalizedPath = stylesheetPath
      .replace(/^\.\//, '')
      .replace(/^\/+/, '');
    const stylePath = resolve(process.cwd(), distDir, normalizedPath);
    const style = (await readFile(stylePath, 'utf8')).replace(
      /url\((['"]?)\.\/([^)'"]+)\1\)/g,
      'url($1assets/$2$1)'
    );
    styleTags.push(`<style data-pray-phone-style="${normalizedPath.replaceAll('"', '&quot;')}">${style.replaceAll('</style', '<\\/style')}</style>`);
  }
  embeddedHtml = embeddedHtml.replace('</head>', () => `    ${styleTags.join('\n    ')}\n  </head>`);

  await writeFile(indexPath, embeddedHtml, 'utf8');
  await rm(resolve(process.cwd(), distDir, 'downloads'), { recursive: true, force: true });
}
if (!phone) {
  // Built-in adhan recordings, fetched only when one plays. The apps ship just Default (AdhanBuiltIn);
  // the other eight live only on the website (adhan-downloads) and are downloaded by choice.
  const adhanSource = resolve(process.cwd(), '..', 'WithinPrayer', 'Resources', 'Raw', 'AdhanBuiltIn');
  await rm(resolve(process.cwd(), distDir, 'adhan'), { recursive: true, force: true });
  await cp(adhanSource, resolve(process.cwd(), distDir, 'adhan'), { recursive: true });
  await cp(resolve(process.cwd(), 'adhan-downloads'), resolve(process.cwd(), distDir, 'adhan'), { recursive: true });
  // Notification sounds (the qada reminder knock), shared with the native apps.
  const soundsSource = resolve(process.cwd(), '..', 'WithinPrayer', 'Resources', 'Raw', 'NotifySounds');
  await rm(resolve(process.cwd(), distDir, 'sounds'), { recursive: true, force: true });
  await cp(soundsSource, resolve(process.cwd(), distDir, 'sounds'), { recursive: true });
}
await run('node', ['scripts/generate-manifest.mjs', ...(phone ? ['--phone'] : [])]);
if (!phone) {
  await writePrivacyPage(resolve(process.cwd(), distDir, 'privacy.html'));
}
if (!love && (!stageOnly || phone)) {
  await run('node', ['scripts/sync-maui-assets.mjs', ...(phone ? ['--phone'] : [])]);
}
if (!phone && !love) {
  await run(process.execPath, ['--experimental-strip-types', 'scripts/test-interface-languages.mjs']);
  await run(process.execPath, ['--experimental-strip-types', 'scripts/test-legacy-windows-update.mjs']);
  await run(process.execPath, ['--experimental-strip-types', 'scripts/test-native-update-monitor.mjs']);
  await run(process.execPath, ['scripts/test-update-integrity.mjs']);
  // A site built for a folder (PRAY_SITE_BASE, GitHub Pages) is a website only, never an app update.
  const appUpdate = String(process.env.PRAY_SITE_BASE ?? '/').replace(/^\/+|\/+$/g, '') === '';
  if (!stageOnly) await publishWebBundle(distDir, 'dist', { appUpdate });
}
writeFileSync(buildStampPath, new Date().toISOString());
