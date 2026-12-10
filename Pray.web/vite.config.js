import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import tailwindcss from '@tailwindcss/vite';
import { tanstackRouter } from '@tanstack/router-plugin/vite';
import { fileURLToPath, URL } from 'node:url';
import { readFile } from 'node:fs/promises';
import { extname, isAbsolute, relative, resolve } from 'node:path';

const wasmRoot = fileURLToPath(new URL('./wasm', import.meta.url));
const soundsRoot = fileURLToPath(new URL('../WithinPrayer/Resources/Raw/NotifySounds', import.meta.url));

function serveWasmDuringDevelopment() {
  return {
    name: 'serve-pray-wasm',
    apply: 'serve',
    configureServer(server) {
      // Notification sounds come from the native resources (the build copies them to dist/sounds).
      server.middlewares.use('/sounds', async (request, response, next) => {
        const name = decodeURIComponent((request.url ?? '').split('?')[0]).replace(/^\/+/, '');
        if (!/^[a-z0-9_]+\.wav$/.test(name)) { next(); return; }
        try {
          response.setHeader('Content-Type', 'audio/wav');
          response.end(await readFile(resolve(soundsRoot, name)));
        } catch {
          next();
        }
      });
      server.middlewares.use('/wasm', async (request, response, next) => {
        try {
          const relativePath = decodeURIComponent((request.url ?? '').split('?')[0]).replace(/^\/+/, '');
          const filePath = resolve(wasmRoot, relativePath);
          const pathFromRoot = relative(wasmRoot, filePath);
          if (pathFromRoot.startsWith('..') || isAbsolute(pathFromRoot)) {
            next();
            return;
          }

          const contentTypes = {
            '.js': 'text/javascript',
            '.json': 'application/json',
            '.wasm': 'application/wasm',
            '.dat': 'application/octet-stream',
          };
          response.setHeader('Content-Type', contentTypes[extname(filePath)] ?? 'application/octet-stream');
          response.end(await readFile(filePath));
        } catch {
          next();
        }
      });
    },
  };
}

function storePreview() {
  return {
    name: 'store-preview',
    apply: 'serve',
    configureServer(server) {
      if (server.config.server.host !== '127.0.0.1') {
        throw new Error('Store preview requires a loopback-only server (127.0.0.1).');
      }
      server.middlewares.use('/__store-preview/lock-widgets', async (request, response, next) => {
        const locale = /^\/(ar|en)\.png$/.exec(request.url ?? '')?.[1];
        if (!locale) { next(); return; }
        try {
          const sample = new URL(`../artifacts/store/WithinPrayer/GooglePlay/preset-screenshots/${locale}/lock-widgets-sample.png`, import.meta.url);
          response.setHeader('Content-Type', 'image/png');
          response.end(await readFile(sample));
        } catch {
          response.statusCode = 404;
          response.end('Lock-screen sample not available.');
        }
      });
    },
    async transformIndexHtml(html) {
      const build = (await readFile(new URL('./version.web.info', import.meta.url), 'utf8')).trim();
      const { cacheEpoch } = JSON.parse(await readFile(new URL('./release.web.json', import.meta.url), 'utf8'));
      return html.replace('</head>', `  <meta name="pray-web-version" content="0.0.${cacheEpoch}.${build}">\n</head>`);
    },
  };
}

export default defineConfig(({ mode }) => ({
  plugins: [
    serveWasmDuringDevelopment(),
    ...(mode === 'store-preview' ? [storePreview()] : []),
    tanstackRouter({
      target: 'react',
      autoCodeSplitting: false,
      routesDirectory: './routes',
      generatedRouteTree: './routeTree.gen.ts',
    }),
    react(),
    tailwindcss(),
  ],
  root: 'src',
  // The published web bundle is also downloaded by installed MAUI apps and opened
  // from file://. Vite's lazy-import CSS preload URLs must resolve beside their
  // module, rather than at file:///assets/. build.mjs roots the HTML entry URLs
  // for HTTP deep links; installed updaters already rewrite those HTML URLs.
  base: './',
  // src/public only holds the installer feed (/downloads, ~1.7 GB of APK/EXE). The embedded phone bundle never
  // ships it (build.mjs deleted it afterwards), so don't copy it at all: faster, and no EBUSY on locked installers.
  publicDir: process.env.PRAY_WEB_TARGET === 'phone' ? false : 'public',
  resolve: {
    alias: {
      '@': fileURLToPath(new URL('./src', import.meta.url))
    }
  },
  build: {
    outDir: process.env.PRAY_WEB_OUTDIR ?? '../dist',
    emptyOutDir: true,
    // MAUI evaluates MauiAsset items before invoking the frontend target. Stable
    // phone names keep that evaluated list valid when Vite replaces the bundle.
    rollupOptions: process.env.PRAY_WEB_TARGET === 'phone' ? {
      output: {
        entryFileNames: 'assets/app.js',
        chunkFileNames: 'assets/chunk-[name].js',
        assetFileNames: 'assets/[name][extname]',
      },
    } : undefined,
  }
}));
