// One command for a Huawei AppGallery upload: node tools/build-huawei-release.mjs
//   1. Version: Play and AppGallery share one version code sequence. If this code was already packaged for either store
//      (artifacts/store/WithinPrayer/{GooglePlay,Huawei}/release-code-<n>), the code and the last number of the display
//      version go up by one, so one code is always the same build in both stores.
//   2. Builds the web UI into the app (npm run build:phone).
//   3. Builds the signed APK (arm64: every AppGallery phone is 64-bit) with the upload key in .signing/ (never committed).
//      The app has no Huawei or Google services in it; the Play update library only runs for a copy installed from Play,
//      and a copy from AppGallery opens its AppGallery page for updates (Platforms/Android/PlayStoreUpdates.cs).
//   4. Copies the APK to artifacts/store/WithinPrayer/Huawei/release-code-<n>/WithinPrayer-<n>-AppGallery.apk.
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
const stores = path.join(root, "artifacts", "store", "WithinPrayer");
const releases = path.join(stores, "Huawei");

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
const packaged = ["GooglePlay", "Huawei"].flatMap((store) => {
  const folder = path.join(stores, store);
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
  console.log(`Version ${display} (${code}) (highest packaged: ${highest || "none"}).`);
}

const started = Date.now();
const run = (command, args, cwd = root) => {
  console.log(`\n> ${command} ${args.join(" ")}`);
  execFileSync(command, args, { cwd, stdio: "inherit", shell: process.platform === "win32" });
};

// 2. Web UI.
run("npm", ["run", "build:phone"], path.join(root, "Pray.web"));

// 3. Signed APK. Passwords are read from a file by the Android build itself (file:), never put on the command line.
// apksigner reads ONE file given for both passwords as line 1 = store, line 2 = key: the key password therefore comes
// from a private temporary copy, removed straight after the build.
const keyPassCopy = path.join(fs.mkdtempSync(path.join(os.tmpdir(), "wp-sign-")), "key-pass.txt");
fs.copyFileSync(passwordFile, keyPassCopy);
try {
run("dotnet", [
  "build", csproj,
  "-f", "net10.0-android", "-c", "Release", "-r", "android-arm64",
  "-t:SignAndroidPackage",
  "-p:AndroidPackageFormat=apk", "-p:AndroidPackageFormats=apk",
  "-p:AndroidKeyStore=true",
  `-p:AndroidSigningKeyStore=${keystore}`,
  `-p:AndroidSigningKeyAlias=${alias}`,
  `-p:AndroidSigningStorePass=file:${passwordFile}`,
  `-p:AndroidSigningKeyPass=file:${keyPassCopy}`,
]);
} finally {
  fs.rmSync(path.dirname(keyPassCopy), { recursive: true, force: true });
}

// 4. Collect: the newest signed APK of this build.
const output = path.join(root, "WithinPrayer", "bin", "Release", "net10.0-android", "android-arm64");
const signed = fs.readdirSync(output).filter((name) => name.endsWith("-Signed.apk"))
  .map((name) => path.join(output, name))
  .sort((a, b) => fs.statSync(b).mtimeMs - fs.statSync(a).mtimeMs)[0];
if (!signed || fs.statSync(signed).mtimeMs < started) { console.error(`No signed APK from this build in ${output}`); process.exit(1); }
const target = path.join(releases, `release-code-${code}`);
fs.mkdirSync(target, { recursive: true });
const apk = path.join(target, `WithinPrayer-${code}-AppGallery.apk`);
fs.copyFileSync(signed, apk);
fs.writeFileSync(path.join(target, "README.txt"), [
  `Within Prayer ${display} (version code ${code}) for Huawei AppGallery.`,
  "",
  `Upload: ${path.basename(apk)} (AppGallery Connect > My apps > Within Prayer > Version information > Software packages).`,
  "Package name: com.rynex.withinprayer. Signed with the upload key in .signing/ (the same key as the Play uploads).",
  "Architecture: arm64-v8a. No HMS or GMS needed.",
  "",
].join("\n"));
console.log(`\nAPK: ${apk} (${(fs.statSync(apk).size / 1048576).toFixed(1)} MB)`);

// 5. Website: after the APK, because the web build also syncs files into the app project.
if (!process.argv.includes("--no-web")) run("npm", ["run", "build"], path.join(root, "Pray.web"));
console.log(`\nUpload folder: ${target}`);
