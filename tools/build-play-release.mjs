// One command for a Google Play upload: node tools/build-play-release.mjs
//   1. Version: if this version code was already packaged for Play (artifacts/.../release-code-<n>), the version code
//      and the last number of the display version go up by one (Play refuses a code it has seen).
//   2. Builds the web UI into the app (npm run build:phone).
//   3. Builds the signed Android App Bundle (arm64) with the upload key in .signing/ (never committed).
//   4. Collects the upload with tools/package-play-release.mjs: .aab, mapping.txt, native-debug-symbols.zip.
//   5. Publishes the website (npm run build -> pray.local.rynex.nl), so the web is never behind a released package.
// Options: --no-bump keeps the version as it is.
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";

const root = path.resolve(import.meta.dirname, "..");
const csproj = path.join(root, "WithinPrayer", "WithinPrayer.csproj");
const signing = path.join(root, ".signing");
const keystore = path.join(signing, "within-prayer-upload.p12");
const passwordFile = path.join(signing, "within-prayer-upload-password.txt");
const alias = "within-prayer-upload";
const releases = path.join(root, "artifacts", "store", "WithinPrayer", "GooglePlay");

for (const file of [keystore, passwordFile]) {
  if (!fs.existsSync(file)) { console.error(`Missing ${file}: the upload key lives in .signing/ (not in git).`); process.exit(1); }
}

// 1. Version.
let project = fs.readFileSync(csproj, "utf8");
const codeMatch = /<ApplicationVersion>(\d+)<\/ApplicationVersion>/.exec(project);
const displayMatch = /<ApplicationDisplayVersion>(\d+)\.(\d+)\.(\d+)<\/ApplicationDisplayVersion>/.exec(project);
if (!codeMatch || !displayMatch) { console.error("No version in WithinPrayer.csproj"); process.exit(1); }
let code = Number(codeMatch[1]);
const packaged = fs.existsSync(releases)
  ? fs.readdirSync(releases).map((name) => /^release-code-(\d+)$/.exec(name)?.[1]).filter(Boolean).map(Number)
  : [];
const highest = Math.max(0, ...packaged);
if (!process.argv.includes("--no-bump") && code <= highest) {
  const next = highest + 1;
  const display = `${displayMatch[1]}.${displayMatch[2]}.${Number(displayMatch[3]) + (next - code)}`;
  // Only the first (shared) version lines; platform-specific ones further down stay as they are.
  project = project.replace(codeMatch[0], `<ApplicationVersion>${next}</ApplicationVersion>`)
    .replace(displayMatch[0], `<ApplicationDisplayVersion>${display}</ApplicationDisplayVersion>`);
  fs.writeFileSync(csproj, project);
  console.log(`Version: ${display} (${next}) — ${code} was already packaged.`);
  code = next;
} else {
  console.log(`Version code ${code} (highest packaged: ${highest || "none"}).`);
}

const run = (command, args, cwd = root) => {
  console.log(`\n> ${command} ${args.join(" ")}`);
  execFileSync(command, args, { cwd, stdio: "inherit", shell: process.platform === "win32" });
};

// 2. Web UI.
run("npm", ["run", "build:phone"], path.join(root, "Pray.web"));

// 3. Signed bundle. Passwords are read from the file by the Android build itself (file:), never put on the command line.
run("dotnet", [
  "build", csproj,
  "-f", "net10.0-android", "-c", "Release", "-r", "android-arm64",
  "-t:SignAndroidPackage",
  "-p:AndroidPackageFormat=aab", "-p:AndroidPackageFormats=aab",
  "-p:AndroidKeyStore=true",
  `-p:AndroidSigningKeyStore=${keystore}`,
  `-p:AndroidSigningKeyAlias=${alias}`,
  `-p:AndroidSigningStorePass=file:${passwordFile}`,
  `-p:AndroidSigningKeyPass=file:${passwordFile}`,
]);

// 4. Collect.
run("node", [path.join("tools", "package-play-release.mjs")]);

// 5. Website: after the bundle, because the web build also syncs files into the app project.
run("npm", ["run", "build"], path.join(root, "Pray.web"));
console.log(`\nUpload folder: ${path.join(releases, `release-code-${code}`)}`);
