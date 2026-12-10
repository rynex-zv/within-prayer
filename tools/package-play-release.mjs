// Collects a Google Play upload from a Release Android build:
//   <name>.aab                  the signed bundle
//   mapping.txt                 the "deobfuscation file" (R8, see WithinPrayer/Platforms/Android/proguard.cfg)
//   native-debug-symbols.zip    <abi>/lib*.so for every native library that still has a symbol table
// Usage: node tools/package-play-release.mjs [--aab <signed.aab>] [--out <folder>]
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";

const root = path.resolve(import.meta.dirname, "..");
const args = Object.fromEntries(process.argv.slice(2).reduce((pairs, value, index, all) => (value.startsWith("--") ? [...pairs, [value.slice(2), all[index + 1]]] : pairs), []));
const project = path.join(root, "WithinPrayer");
const versionCode = /<ApplicationVersion>(\d+)<\/ApplicationVersion>/.exec(fs.readFileSync(path.join(project, "WithinPrayer.csproj"), "utf8"))?.[1] ?? "unknown";
const binRoot = path.join(project, "bin", "Release", "net10.0-android");
const objRoot = path.join(project, "obj", "Release", "net10.0-android");

const aab = args.aab ? path.resolve(args.aab) : newest(walk(binRoot).filter((file) => file.endsWith("-Signed.aab")));
if (!aab || !fs.existsSync(aab)) fail(`No signed bundle found under ${binRoot}. Build first.`);
const mapping = newest([...walk(binRoot), ...walk(objRoot)].filter((file) => path.basename(file) === "mapping.txt"));
if (!mapping) fail("No mapping.txt: the Release build did not run R8 (AndroidLinkTool=r8).");
if (fs.statSync(mapping).mtimeMs < fs.statSync(aab).mtimeMs - 15 * 60 * 1000) fail(`mapping.txt is older than the bundle: ${mapping}`);

const out = path.resolve(args.out ?? path.join(root, "artifacts", "store", "WithinPrayer", "GooglePlay", `release-code-${versionCode}`));
fs.rmSync(out, { recursive: true, force: true });
fs.mkdirSync(out, { recursive: true });
fs.copyFileSync(aab, path.join(out, `WithinPrayer-${versionCode}-Play.aab`));
fs.copyFileSync(mapping, path.join(out, "mapping.txt"));

// Native symbols, <abi>/lib*.so as Play expects. Source: the libraries inside the bundle itself (so they are exactly
// the shipped ones; the .NET runtime keeps its debug info there), with the unstripped libxamarin-app twin
// (libxamarin-app.dbg.so, written next to the bundle's copy) in place of its stripped copy. Libraries without a
// symbol table or debug info are left out: they add nothing for Play.
const staging = path.join(out, "native-debug-symbols");
const extracted = path.join(out, "bundle-libs");
fs.mkdirSync(extracted, { recursive: true });
execFileSync(winTar(), ["-x", "-f", aab, "-C", extracted, "base/lib"], { stdio: "inherit" });
const bundleTime = fs.statSync(aab).mtimeMs;
const twins = new Map(walk(objRoot)
  .filter((file) => file.endsWith(".dbg.so") && Math.abs(fs.statSync(file).mtimeMs - bundleTime) < 3 * 60 * 60 * 1000)
  .map((file) => [`${/[\\/](arm64-v8a|armeabi-v7a|x86_64|x86)[\\/]/.exec(file)?.[1]}/${path.basename(file).replace(/\.dbg\.so$/, ".so")}`, file]));
const kept = [];
const skipped = [];
for (const file of walk(path.join(extracted, "base", "lib")).filter((file) => file.endsWith(".so"))) {
  const abi = path.basename(path.dirname(file));
  const name = path.basename(file);
  const source = twins.get(`${abi}/${name}`) ?? file;
  const sections = elfSections(source);
  if (sections.some((section) => section === ".symtab" || section.startsWith(".debug_"))) {
    const target = path.join(staging, abi, name);
    fs.mkdirSync(path.dirname(target), { recursive: true });
    fs.copyFileSync(source, target);
    kept.push(`${abi}/${name}${source === file ? "" : " (unstripped)"}`);
  } else {
    skipped.push(`${abi}/${name}`);
  }
}
fs.rmSync(extracted, { recursive: true, force: true });
const uniqueKept = [...new Set(kept)].sort();
if (uniqueKept.length > 0) {
  // Windows tar (bsdtar) writes zip files with -a; entries are <abi>/lib*.so as Play expects.
  execFileSync(winTar(), ["-a", "-c", "-f", path.join(out, "native-debug-symbols.zip"), "-C", staging, ...fs.readdirSync(staging)], { stdio: "inherit" });
}
fs.rmSync(staging, { recursive: true, force: true });

const report = [
  `Version code: ${versionCode}`,
  `Bundle: ${aab}`,
  `Mapping: ${mapping} (${fs.statSync(mapping).size} bytes)`,
  `Native libraries with symbols (${uniqueKept.length}): ${uniqueKept.join(", ") || "none"}`,
  `Native libraries without symbols, left out (${new Set(skipped).size}): ${[...new Set(skipped)].sort().join(", ") || "none"}`,
].join("\n");
fs.writeFileSync(path.join(out, "README.txt"), report + "\n");
console.log(report);
console.log(`\nUpload folder: ${out}`);

function elfSections(file) {
  const fd = fs.openSync(file, "r");
  try {
    const header = Buffer.alloc(64);
    fs.readSync(fd, header, 0, 64, 0);
    if (header.readUInt32BE(0) !== 0x7f454c46) return [];
    const is64 = header[4] === 2;
    const little = header[5] === 1;
    const u16 = (buffer, offset) => (little ? buffer.readUInt16LE(offset) : buffer.readUInt16BE(offset));
    const u32 = (buffer, offset) => (little ? buffer.readUInt32LE(offset) : buffer.readUInt32BE(offset));
    const u64 = (buffer, offset) => Number(little ? buffer.readBigUInt64LE(offset) : buffer.readBigUInt64BE(offset));
    const shoff = is64 ? u64(header, 0x28) : u32(header, 0x20);
    const shentsize = u16(header, is64 ? 0x3a : 0x2e);
    const shnum = u16(header, is64 ? 0x3c : 0x30);
    const shstrndx = u16(header, is64 ? 0x3e : 0x32);
    if (!shoff || !shnum || shstrndx >= shnum) return [];
    const table = Buffer.alloc(shentsize * shnum);
    fs.readSync(fd, table, 0, table.length, shoff);
    const at = (index) => index * shentsize;
    const strOffset = is64 ? u64(table, at(shstrndx) + 0x18) : u32(table, at(shstrndx) + 0x10);
    const strSize = is64 ? u64(table, at(shstrndx) + 0x20) : u32(table, at(shstrndx) + 0x14);
    const names = Buffer.alloc(strSize);
    fs.readSync(fd, names, 0, strSize, strOffset);
    const sections = [];
    for (let index = 0; index < shnum; index += 1) {
      const nameOffset = u32(table, at(index));
      const end = names.indexOf(0, nameOffset);
      sections.push(names.toString("latin1", nameOffset, end < 0 ? undefined : end));
    }
    return sections;
  } catch {
    return [];
  } finally {
    fs.closeSync(fd);
  }
}

// Windows bsdtar (System32), not Git's GNU tar, which cannot write zip files and misreads C: paths.
function winTar() {
  const system = path.join(process.env.SystemRoot ?? "C:\\Windows", "System32", "tar.exe");
  return fs.existsSync(system) ? system : "tar";
}

function walk(directory) {
  if (!fs.existsSync(directory)) return [];
  const files = [];
  for (const entry of fs.readdirSync(directory, { withFileTypes: true })) {
    const full = path.join(directory, entry.name);
    if (entry.isDirectory()) files.push(...walk(full));
    else files.push(full);
  }
  return files;
}

function newest(files) {
  return files.sort((a, b) => fs.statSync(b).mtimeMs - fs.statSync(a).mtimeMs)[0];
}

function fail(message) {
  console.error(message);
  process.exit(1);
}
