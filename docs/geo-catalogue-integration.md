# Optional place catalogue

The saved location is still authoritative in the existing Core/settings repository. The API is an optional source of choices; a failed refresh cannot select a different location or discard coordinates, place ID, region or timezone. GPS, manual coordinate input, native remembered places and the original six canonical cities remain supported.

## Local layers

- The six original canonical entries keep their coordinates and priority.
- `WithinPrayer.Core/Resources/Geo/starter.json` provides 252 source country entries and 997 major places. It is 57,748 UTF-8 bytes, below 300,000 bytes even without compression. It contains country/timezone dictionaries and compact rows. It is embedded in Core and imported by the shared catalogue backend, so browser and native builds work without an initial download.
- Previously downloaded starters and complete country packs are reconstructable caches. They never own the selected location. Complete packs are restored when the picker opens, without requiring the API or another country selection.
- The selected place remains available while browsing. An unrelated saved place is never inserted into text search results.

## Display names and worldwide search

Country ISO codes are trimmed and uppercased when Core settings or native provider results are constructed, including deserialization of old saved GPS values. Presentation resolves those codes to full names; `nl` displays as `هولندا` in Arabic. Display labels never change precise GPS coordinates or assign a nearby city ID.

Platform reverse-geocoding confirmations include transient `addressResolved` metadata and clear catalogue ID/region. Core keeps names resolved for that exact point even when a small GPS move returns the same town, and does not validate provider boundaries against the sparse starter's nearest city. Ordinary coordinate edits still clear stale labels. This metadata is not stored in location settings. Both browser refresh/reverse and native reverse-geocoding use it.

In both onboarding and Settings, the search input is above the country/city selectors. Typing searches worldwide; choosing a country without typing browses that country. Results appear in a separate list directly below the input, with region/country for disambiguation. The selected city remains visible in its own selector while searching. Typing does not save a location. Only explicit result selection changes the country, coordinates, ID and timezone. Remote ordering is preserved because the server knows exact alternative-name matches that are absent from local packs.

Search requests use `lang=ar` or `lang=en`, and cache keys include language, query and country. Canonical `/countries` remains compatible with existing installed native transports; country display is localized locally. Verified Arabic labels are cached separately from original names. No individual-ID or new native transport path is required.

`display-names.ar.json` contains verified Arabic labels for 730 of the 997 bundled starter places, plus 264 Unicode CLDR country labels. Together with the starter it uses 127,835 raw bytes, below 300 KB. Regenerate with `python scripts/build-geo-display-names.py --source <verified-ar.json.gz>`; source checksums are recorded in `display-names-provenance.json`. Online Arabic labels come from the API's verified GeoNames aliases. Places without a verified translation retain their source names. Unicode attribution and the full license are available in Credits and included in both frontend targets.

Rebuild the tiny bundled data with `python scripts/build-geo-starter.py` from the repository root. This uses official GeoNames countryInfo/cities15000 exports and requires no application API. The script enforces the raw 300 KB ceiling. Source checksums, selection rule and sizes are in `Resources/Geo/provenance.json`. Some source country entries have no populated place in this reduced subset.

## Network and downloads

Public base: `https://api-app.rynex.nl/api/v1/geo`.

Initialize countries and the starter in the background only when the place picker opens (Settings or the manual-location onboarding step). Application startup, refresh, resume, prayer calculation and app updates do not initialize the catalogue or contact the geo API. A server starter is downloaded only when **both** declared compressed and decoded sizes are below 300,000 bytes; the API's general 2 MB publication budget is not the app's budget. Otherwise retain the bundled/last valid starter.

Selecting a country explicitly starts loading all its manifest chunks in the background. This follows the user's instruction for this app and overrides the server documentation's generic instruction not to download packs on selection. Country packs are never fetched at startup. Existing first-local-city selection remains; countries without an available local city stay a picker draft until a place is chosen, avoiding saving a new country against old coordinates.

Validate manifest version, host/path, per-file sizes, compressed SHA-256, gzip, schema, dictionary references, numeric coordinates, country, record count and complete country coverage. Publish a new complete pack only after all chunks pass. Verified chunks are cached individually by hash so an interruption or 429 can resume. A small versioned country marker points to the complete set; a failed refresh leaves the previous marker intact. This also avoids sending a single enormous country JSON blob through a native bridge.

Search local data immediately; debounce remote search 300 ms, abort superseded searches and reject stale UI results. Merge by numeric ID. Display region to distinguish names. Keep server alias matches even when the displayed name does not share the typed prefix. Render at most 100 options and ask the user to refine the query; the complete downloaded country remains locally searchable.

HTTP response bodies/ETags are cached in bounded memory for five minutes and revalidated using If-None-Match. Respect Retry-After (seconds or date), persist retry deadlines, and apply exponential backoff. No health polling or administrator endpoints. Empty online results, missing offline results and API failures have separate messages. A later selection/refresh after the retry deadline can recover without reinstalling.

## Boundaries

Routes use the reusable `PlacePicker` and `geoClient`/AppClient. Selected places enter the existing `settings.update` workflow with ID, names, region, exact coordinates and supplied IANA timezone; no new authority or settings store is introduced.

The selected backend delegates geo catalogue queries to the shared `native/geoCatalogueBackend.ts` workflow before entering Core settings transactions. This module owns only reconstructable catalogue data, not authoritative settings. Browser ports use fetch and a separate IndexedDB cache. Native ports use `geo.transport` into `GeoCatalogueTransport` for native HTTP and atomic files in CacheDirectory. This works from phone file WebViews without a CORS null-origin allowance. The native port permits only fixed public geo paths and fixed cache keys; no admin or generic proxy access.

Native gzip verification/decoding uses Core `GeoArchive`; phone WebViews do not need WebCrypto or DecompressionStream. Browser ports use WebCrypto and gzip streams. Neither path double-decompresses application/gzip archives.

Noda Time's bundled TZDB resolves IANA IDs even when Windows has no mapping (for example Antarctica/Troll). Calculation, clock and alert conversions use it while preserving BCL support for legacy Windows IDs. Catalogue-selected manual places retain the supplied IANA ID during normalization. Coordinate edits clear catalogue identity and use the existing coordinate-derived timezone workflow.

The pre-existing browser IP cache used an extra localStorage writer that failed the repository's architecture check. It now uses the same browser cache port, retaining its per-IP reuse behavior. No new localStorage writers were added.

## Credits and verification

About has a button to `/settings/credits`, including GeoNames attribution, CC BY 4.0, reduced-dataset notice and the other location/calculation dependencies. New labels cover English, Arabic, French, Spanish and Turkish.

Checks:

```
cd Pray.web
npm run typecheck
npm run check:architecture
npm run test:geo
npm run test:geo-ui
node scripts/test-geo-ui.mjs --native
```

The UI check uses disposable browser storage and fixture multi-chunk packs; it verifies onboarding, same-name towns, alias search, saved coordinates/timezone and country-cache restoration after API failure, and credits navigation. Native mode requires a freshly built Windows automation executable and uses its isolated settings; the unrelated About native-download manifest is stubbed because that endpoint currently lacks CORS permission for the local Windows origin. It checks the real geo HTTP port and fallback, not a successful live country download while the API is still indexing.

Also run the full Core tests and build web, phone, Windows and Android targets. `artifacts/geo-verification` contains current UI screenshots and results. Do not equate an Android build with physical-phone testing or a local build with production deployment.
