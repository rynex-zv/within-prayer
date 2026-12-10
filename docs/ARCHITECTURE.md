# WithinPrayer Architecture

WithinPrayer is one repository with three runtime surfaces. The current app still has product-specific folder names, but the template architecture uses generic roles so new projects can be created with clean names.

| Template role | Current path | Responsibility |
| --- | --- | --- |
| `core` | `WithinPrayer.Core` | Business logic, app defaults, labels, validation, prayer data, tasbih data, qibla data, and web RPC behavior |
| `web.client` | `Pray.web` | React user interface and runtime adapter calls |
| `app.host` | `WithinPrayer` | MAUI phone and Windows shell, native permissions, storage, notifications, alerts, calls, email, and hosted web assets |
| `web.bridge` | `WithinPrayer.WebBridge` | Browser WebAssembly connector only |
| `core.tests` | `WithinPrayer.Tests` | Core and contract tests |

## Runtime Flow

```text
React UI
  |
  v
mauiCall / coreClient
  |
  |-- MAUI bridge: phone and Windows native app
  |-- WASM bridge: standalone browser web app
  |-- generated Core contract: Lovable-readable schema and preview constants
  |-- HTTP backend: optional future adapter
```

The UI always talks to one adapter shape. The selected adapter depends on the runtime:

- MAUI app: `window.mauiWebber` handles RPC and native actions.
- Browser app: `WithinPrayer.WebBridge` loads Core through .NET WebAssembly.
- Lovable/design work: generated contract files provide stable method names, labels, defaults, and options.

## Source of Truth

Core remains the source of truth. If the web needs new app data, labels, defaults, validation, or method behavior, add it to the `core` project first. In this repo that is `WithinPrayer.Core`. Then run the contract generator so the `web.client` generated contract updates.

Do not duplicate Core rules in React. React can own presentation state, component layout, form interaction, and web-only capability fallbacks. It should not own prayer math, qibla math, tasbih defaults, app catalogs, settings defaults, or platform-neutral status messages.

## WebBridge Boundary

`web.bridge` should stay small. In this repo that is `WithinPrayer.WebBridge`:

- Parse the incoming method name and JSON payload.
- Call `WebCoreRpcDispatcher` from Core.
- Serialize the response envelope.
- Return clean errors from Core-owned error formatting.

Any app string or feature branch inside WebBridge is a bug. Move it to Core or to the generated web contract.

## Remote Web Update Contract

The standalone web app must not trap users on a broken cached build.

- The first remote-web app-code request is `version.web.json` with `cache: no-store`; `version.web.info` remains numeric-only for legacy native updaters.
- `version.web.json` owns the display/cache version, currently shaped as `0.0.<cacheEpoch>.<build>`. Increment `cacheEpoch` when users must move out of a potentially broken service-worker/cache line.
- `version.web.json`, `version.web.info`, `pray-sw.js`, and `webber-manifest.json` are never precached and must be served with cache disabled.
- A new remote web version is downloaded into a separate `pray-web-<version>` cache while the current app keeps running.
- `Pray.web/release.web.json` persists the full-release `cacheEpoch`. Normal builds increment only the final build number (subversion); a full release increments the epoch. The default minimum supported version is the epoch floor `0.0.<cacheEpoch>.0`, not each subversion.
- A full release automatically activates only after its complete cache downloads, claims clients and reloads them. Same-epoch subversions wait for acceptance in Settings → About. No automatic popup, backdrop, focus trap or route interruption is shown. No partial cache state is shown as ready.
- Pressing Update posts `SKIP_WAITING`, reloads the current URL, and stores `pray.web.commitVersion`.
- Update and recovery state stays in sessionStorage, never in the address bar. Legacy `pray-version` and `pray-restart` parameters are removed synchronously before app startup, even if Core/bootstrap fails. Updates and clean runtime reloads preserve the real route, other query parameters and hash.
- Only after the new app boots successfully does the active worker receive `COMMIT_VERSION` and delete older `pray-web-*` caches.
- If a route no longer exists after a future route change, the app should fall back to Today rather than leaving the shell blank.
- Native installer downloads are independent from the remote-web shell version. `/downloads/manifest.json` is served with cache disabled, fetched network-first with a cache-busting query, and must not be hidden just because the installer's embedded web build is older than or equal to the currently loaded web shell.
- APK, EXE, ZIP, and native download manifests are never part of the service-worker precache or the native embedded-web manifest.

## Repository Shape

This repository is the canonical `WithinPrayer` repo. Keep all shared source, generated contracts, web UI, native shells, and template tooling here until there is a strong reason to split them.

Generic template ownership:

```text
core/                         Core logic and web RPC dispatcher
web.bridge/                   WASM connector only
web.client/                   Lovable-editable React app
web.client/src/generated/     Generated files from Core; do not hand-edit
app.host/                     MAUI phone and Windows app
core.tests/                   Core and contract tests
tools/generate-web-contracts/ Core-to-web contract generator
docs/                         Architecture and collaboration rules
```

Current repo mapping:

```text
core/       -> WithinPrayer.Core/
web.bridge/ -> WithinPrayer.WebBridge/
web.client/ -> Pray.web/
app.host/   -> WithinPrayer/
core.tests/ -> WithinPrayer.Tests/
```

When refactoring folders, move one role at a time and update build scripts immediately. Do not mix role renames with feature changes.

## Refactor Rule

Move folder-by-folder. Do not reorganize the whole repo in one pass. Each refactor should keep these checks green:

- Core builds.
- WebBridge builds.
- Web typecheck passes.
- Web production build passes.
- The main web routes render through the generated/Core contract.

## Visual Studio Template Direction

The future template should be a project-family template, not a copy of WithinPrayer-specific folder names. When creating a new app in Visual Studio, the template should let the developer choose the project shape, then create folders using generic role names:

- `core`
- `web.client`
- `web.bridge`
- `app.host`
- `core.tests`

The app name should be applied to namespaces, assembly names, package names, display names, and bundle identifiers. It should not replace the role names. For example, a new app called `MyPrayerApp` should still have a `web.client` folder rather than `MyPrayerApp.web` unless the developer explicitly chooses product-specific folders.

Suggested template choices:

- `Full App`: `core`, `web.client`, `web.bridge`, `app.host`, `core.tests`
- `Web Only`: `core`, `web.client`, `web.bridge`, `core.tests`
- `Native Host Only`: `core`, `app.host`, `core.tests`

This keeps the template maintainable and makes Lovable instructions stable across projects.
