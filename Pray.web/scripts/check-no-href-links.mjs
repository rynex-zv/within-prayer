// The app never puts an address on an element: a real link shows its URL in the browser corner on hover and
// offers "open / copy link" on a phone's long press. In-app navigation uses AppLink, outside pages openOutside.
import { readdir, readFile } from "node:fs/promises";
import { join, relative } from "node:path";

const root = new URL("../src/", import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, "$1");
const skip = new Set(["generated", "public"]);
const problems = [];

async function walk(directory) {
  for (const entry of await readdir(directory, { withFileTypes: true })) {
    const path = join(directory, entry.name);
    if (entry.isDirectory()) { if (!skip.has(entry.name)) await walk(path); continue; }
    if (!/\.(tsx|jsx)$/.test(entry.name)) continue;
    const text = await readFile(path, "utf8");
    text.split(/\r?\n/).forEach((line, index) => {
      const where = `${relative(root, path)}:${index + 1}`;
      // SVG <use href> points at a drawing in the same SVG, not a page.
      if (/\bhref\s*=\s*[{"']/.test(line) && !/<use\b/.test(line)) problems.push(`${where} has an href attribute: use AppLink or openOutside`);
      if (/import\s*\{[^}]*\bLink\b[^}]*\}\s*from\s*"@tanstack\/react-router"/.test(line)) problems.push(`${where} imports the router Link: use AppLink`);
    });
  }
}

await walk(root);
if (problems.length) {
  console.error(problems.join("\n"));
  process.exit(1);
}
console.log("No hoverable links.");
