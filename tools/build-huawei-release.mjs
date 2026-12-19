// Huawei AppGallery only: the same as node tools/build-store-release.mjs --store huawei (all options pass through).
import { execFileSync } from "node:child_process";
import path from "node:path";

execFileSync(process.execPath, [path.join(import.meta.dirname, "build-store-release.mjs"), "--store", "huawei", ...process.argv.slice(2)], { stdio: "inherit" });
