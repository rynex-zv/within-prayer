// Store packages besides Google Play, in one run with one version:
//   node tools/build-store-release.mjs                      (all: huawei, amazon, honor, galaxy, fdroid)
//   node tools/build-store-release.mjs --store amazon,honor (only these)
//   1. Version: if this version code was already packaged for any store of this run
//      (artifacts/store/WithinPrayer/<Store>/release-code-<n>), the code and the last number of the display version
//      go up by one. Every store of one run gets the same version.
//   2. Builds the web UI into the app once (npm run build:phone).
//   3. Per store: a signed APK with the upload key in .signing/ (never committed), built with -p:WithinPrayerStore=<id>,
//      which leaves the Google Play library out (WithinPrayer.csproj). A copy installed from that store opens its page
//      in that store for updates (Platforms/Android/PlayStoreUpdates.cs) and is never offered the website APK.
//   4. Copies it to artifacts/store/WithinPrayer/<Store>/release-code-<n>/WithinPrayer-<n>-<Name>.apk with a README.
//   5. Publishes the website (npm run build -> pray.local.rynex.nl), so the web is never behind a released package.
// Options: --no-bump keeps the version as it is; --no-web skips step 5.
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";

const root = path.resolve(import.meta.dirname, "..");
const csproj = path.join(root, "WithinPrayer", "WithinPrayer.csproj");
const signing = path.join(root, ".signing");
const keystore = path.join(signing, "within-prayer-upload.p12");
const passwordFile = path.join(signing, "within-prayer-upload-password.txt");
const alias = "within-prayer-upload";
const storesRoot = path.join(root, "artifacts", "store", "WithinPrayer");

// abis: every store's phones are 64-bit, except Fire tablets and old phones on F-Droid, which can still be 32-bit only.
const stores = {
  huawei: { folder: "Huawei", name: "AppGallery", abis: ["android-arm64"],
    upload: "AppGallery Connect > My apps > Within Prayer > Version information > Software packages." },
  amazon: { folder: "Amazon", name: "Amazon", abis: ["android-arm", "android-arm64"],
    upload: "Amazon Developer Console > Apps > Within Prayer > (new version) > Files > Upload APK. Amazon re-signs the app." },
  honor: { folder: "Honor", name: "Honor", abis: ["android-arm64"],
    upload: "HONOR Developers > App Market > My apps > Within Prayer > Version > Upload package." },
  galaxy: { folder: "GalaxyStore", name: "GalaxyStore", abis: ["android-arm64"],
    upload: "Samsung Galaxy Store Seller Portal > Applications > Within Prayer > Binary > Add binary." },
  fdroid: { folder: "FDroid", name: "FDroid", abis: ["android-arm", "android-arm64"],
    upload: "F-Droid builds apps from their source code itself: this APK is for a self-hosted F-Droid repository, or to compare with F-Droid's build (reproducible builds). See the README in this folder." },
};

const storeArg = process.argv.find((arg) => arg.startsWith("--store"));
const storeList = storeArg
  ? (storeArg.includes("=") ? storeArg.split("=")[1] : process.argv[process.argv.indexOf(storeArg) + 1]).split(",").map((s) => s.trim())
  : Object.keys(stores);
for (const id of storeList) {
  if (!stores[id]) { console.error(`Unknown store "${id}". Known: ${Object.keys(stores).join(", ")} (Google Play: tools/build-play-release.mjs).`); process.exit(1); }
}

for (const file of [keystore, passwordFile]) {
  if (!fs.existsSync(file)) { console.error(`Missing ${file}: the upload key lives in .signing/ (not in git).`); process.exit(1); }
}

// 1. Version.
let project = fs.readFileSync(csproj, "utf8");
const codeMatch = /<ApplicationVersion>(\d+)<\/ApplicationVersion>/.exec(project);
const displayMatch = /<ApplicationDisplayVersion>(\d+)\.(\d+)\.(\d+)<\/ApplicationDisplayVersion>/.exec(project);
if (!codeMatch || !displayMatch) { console.error("No version in WithinPrayer.csproj"); process.exit(1); }
let code = Number(codeMatch[1]);
let display = `${displayMatch[1]}.${displayMatch[2]}.${displayMatch[3]}`;
const packaged = storeList.flatMap((id) => {
  const folder = path.join(storesRoot, stores[id].folder);
  return fs.existsSync(folder)
    ? fs.readdirSync(folder).map((name) => /^release-code-(\d+)$/.exec(name)?.[1]).filter(Boolean).map(Number)
    : [];
});
const highest = Math.max(0, ...packaged);
if (!process.argv.includes("--no-bump") && code <= highest) {
  const next = highest + 1;
  display = `${displayMatch[1]}.${displayMatch[2]}.${Number(displayMatch[3]) + (next - code)}`;
  // Only the first (shared) version lines; platform-specific ones further down stay as they are.
  project = project.replace(codeMatch[0], `<ApplicationVersion>${next}</ApplicationVersion>`)
    .replace(displayMatch[0], `<ApplicationDisplayVersion>${display}</ApplicationDisplayVersion>`);
  fs.writeFileSync(csproj, project);
  console.log(`Version: ${display} (${next}) — ${code} was already packaged.`);
  code = next;
} else {
  console.log(`Version ${display} (${code}) (highest packaged for these stores: ${highest || "none"}).`);
}

const run = (command, args, cwd = root) => {
  console.log(`\n> ${command} ${args.join(" ")}`);
  execFileSync(command, args, { cwd, stdio: "inherit", shell: process.platform === "win32" });
};

// 2. Web UI.
run("npm", ["run", "build:phone"], path.join(root, "Pray.web"));

// apksigner reads ONE file given for both passwords as line 1 = store, line 2 = key: the key password therefore comes
// from a private temporary copy, removed when the run ends. Passwords never go on the command line.
const keyPassDir = fs.mkdtempSync(path.join(os.tmpdir(), "wp-sign-"));
const keyPassCopy = path.join(keyPassDir, "key-pass.txt");
fs.copyFileSync(passwordFile, keyPassCopy);
const built = [];
try {
  for (const id of storeList) {
    const store = stores[id];
    const started = Date.now();
    // 3. Signed APK for this store.
    const oneAbi = store.abis.length === 1;
    run("dotnet", [
      "build", csproj,
      "-f", "net10.0-android", "-c", "Release",
      ...(oneAbi ? ["-r", store.abis[0]] : [`-p:WithinPrayerAndroidAbis=${store.abis.join("+")}`]),
      "-t:SignAndroidPackage",
      `-p:WithinPrayerStore=${id}`,
      "-p:AndroidPackageFormat=apk", "-p:AndroidPackageFormats=apk",
      "-p:AndroidKeyStore=true",
      `-p:AndroidSigningKeyStore=${keystore}`,
      `-p:AndroidSigningKeyAlias=${alias}`,
      `-p:AndroidSigningStorePass=file:${passwordFile}`,
      `-p:AndroidSigningKeyPass=file:${keyPassCopy}`,
    ]);

    // 4. Collect: the signed APK this build just wrote.
    const output = path.join(root, "WithinPrayer", "bin", "Release", "net10.0-android", ...(oneAbi ? [store.abis[0]] : []));
    const signed = fs.readdirSync(output).filter((name) => name.endsWith("-Signed.apk"))
      .map((name) => path.join(output, name))
      .sort((a, b) => fs.statSync(b).mtimeMs - fs.statSync(a).mtimeMs)[0];
    if (!signed || fs.statSync(signed).mtimeMs < started) { console.error(`No signed APK from this build in ${output}`); process.exit(1); }
    const target = path.join(storesRoot, store.folder, `release-code-${code}`);
    fs.mkdirSync(target, { recursive: true });
    const apk = path.join(target, `WithinPrayer-${code}-${store.name}.apk`);
    fs.copyFileSync(signed, apk);
    fs.writeFileSync(path.join(target, "README.txt"), [
      `Within Prayer ${display} (version code ${code}) for ${store.folder}.`,
      "",
      `Package: ${path.basename(apk)}`,
      `Upload: ${store.upload}`,
      "Package name: com.rynex.withinprayer. Signed with the upload key in .signing/ (the same key as the Play uploads).",
      `Architectures: ${store.abis.map((abi) => abi.replace("android-arm64", "arm64-v8a").replace("android-arm", "armeabi-v7a")).join(", ")}.`,
      "No Google Play, Google services or Huawei services inside: the app needs none of them.",
      "",
    ].join("\n"));
    built.push(apk);
    console.log(`\nAPK: ${apk} (${(fs.statSync(apk).size / 1048576).toFixed(1)} MB)`);
  }
} finally {
  fs.rmSync(keyPassDir, { recursive: true, force: true });
}

// 5. Website: after the APKs, because the web build also syncs files into the app project.
if (!process.argv.includes("--no-web")) run("npm", ["run", "build"], path.join(root, "Pray.web"));
console.log(`\nBuilt ${display} (${code}):\n${built.map((apk) => `  ${apk}`).join("\n")}`);
