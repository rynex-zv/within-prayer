# Native release 0.0.507

Published Windows x64 ZIP and Android APK through the existing website downloads manifest. Both contain interface 0.0.3.642; the web release epoch stays at 3.

- Android: application ID `com.rynex.prayer`, version name `0.0.507`, version code `9`, ARM64 and x86_64.
- Windows: unpackaged x64, framework-dependent .NET 10 Desktop Runtime; extract the whole ZIP and run `PrayAdFree.exe`. WebView2 Runtime is required.
- Downloads: `https://pray.rynex.nl/downloads/manifest.json` points both platforms to this release.
- Android APK: `PrayAdFree-Android-0.0.507-web642.apk`, 150486534 bytes, SHA-256 `ba5bc104ffa317b39a243fce09d202c43a8efe6f02c9fd79d1cda35c5e951e9a`.
- Windows ZIP: `PrayAdFree-Windows-x64-0.0.507-web642.zip`, 129999643 bytes, SHA-256 `cca759c4f250c57bf017ef9a318bfd8ce3e007e27bae8cd4ae27ca78a013686e`.

## Verification

- Both public downloads returned the correct MIME type and matched the full local file SHA-256.
- Windows Release executable launched successfully and rendered saved location and prayer times. Visual evidence: `artifacts/native-release-2026-12-01/windows-release.png`.
- Android package metadata and embedded web metadata were read from the actual APK. `apksigner verify` passed; its signing certificate matches the previous public 0.0.506 APK (SHA-256 `c8d53e09bd94867f5958c6053283315c90f65da251a91061fe62eacd06b4c357`).
- The certificate is **Android Debug**, retained for direct-download update compatibility. This APK is not a Google Play production release. No physical Android device was connected; installation, alarms, and upgrade behavior on a phone remain unverified.
- All 521 Core/SDK tests passed; TypeScript and architecture checks passed.
- ZIP contents were checked for the executable, assembly, runtime configuration, embedded web files, and README. The WebView2 runtime profile is excluded.

## Build and packaging details

Built the phone interface once with `PRAY_WEB_BUILD_VERSION=642`, then used `SkipFrontendBuild=true` for both native publishes to embed the same output.

Windows publication passed with `dotnet publish PrayAdFree/PrayAdFree.csproj -c Release -f net10.0-windows10.0.19041.0 --no-restore --self-contained false -p:SkipFrontendBuild=true -o artifacts/native/windows-x64-0.0.507` after restoring the Windows dependencies and Core. Avoid passing a global Windows RID during multi-target restore: it asks the Android target for an unavailable Mono Windows runtime. Passing `-r win-x64` to publish also caused an inconsistent RID-specific MauiWebber PRI lookup; the default Windows RID resolves to x64 correctly.

Android publication passed with `dotnet publish PrayAdFree/PrayAdFree.csproj -c Release -f net10.0-android -p:SkipFrontendBuild=true -p:AndroidPackageFormats=apk -p:AndroidPackageFormat=apk`.

`tools/Package-NativeDownloads.ps1 -WebVersion 642 -WindowsSource artifacts/native/windows-x64-0.0.507` packages both downloads. Windows source is now mandatory; the tool validates its native and embedded web versions and excludes `*.WebView2` profiles. The existing version contract test now compares parsed metadata instead of hard-coding one historical version.

Copied only the two new files into the IIS-served `Pray.web/dist/downloads` directory, then replaced its downloads manifest. The existing web application bundle was preserved.

Build logs, checks, signature output, and public hashes: `artifacts/native-release-2026-12-01/`.
