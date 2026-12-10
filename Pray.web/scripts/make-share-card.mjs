// Renders the link preview card (Open Graph image, 1200x630) shown when the website link is shared in
// WhatsApp, SMS, Instagram, Telegram, X and so on. Uses the app's own fonts and real store screenshots.
// Usage: node scripts/make-share-card.mjs [outDir]   (writes share-card.jpg)
import { existsSync, readFileSync, mkdirSync } from "node:fs";
import { resolve, dirname } from "node:path";
import { fileURLToPath } from "node:url";
import { chromium } from "playwright-core";

const webRoot = resolve(dirname(fileURLToPath(import.meta.url)), "..");
const repoRoot = resolve(webRoot, "..");
const outDir = resolve(process.argv[2] ?? resolve(webRoot, "src", "public"));
const shots = resolve(repoRoot, "artifacts", "store", "WithinPrayer", "GooglePlay", "preset-screenshots", "en");

const dataUrl = (file, type) => `data:${type};base64,${readFileSync(file).toString("base64")}`;
const font = (name) => dataUrl(resolve(webRoot, "node_modules", "@fontsource", name.split("-")[0], "files", `${name}.woff2`), "font/woff2");
const appIcon = dataUrl(resolve(repoRoot, "WithinPrayer", "Resources", "AppIcon", "PlayStore", "appicon-512.png"), "image/png");
const shot = (name) => dataUrl(resolve(shots, name), "image/png");

const html = `<!doctype html><html><head><meta charset="utf-8"><style>
@font-face{font-family:Inter;font-weight:400;src:url(${font("inter-latin-400-normal")})}
@font-face{font-family:Inter;font-weight:600;src:url(${font("inter-latin-600-normal")})}
@font-face{font-family:Inter;font-weight:800;src:url(${font("inter-latin-800-normal")})}
@font-face{font-family:Amiri;font-weight:700;src:url(${font("amiri-arabic-700-normal")})}
*{margin:0;box-sizing:border-box}
body{width:1200px;height:630px;overflow:hidden;font-family:Inter,sans-serif;color:#f4efe2;
  background:radial-gradient(900px 600px at 85% 110%,#0f5a4c 0%,rgba(15,90,76,0) 60%),
             radial-gradient(700px 500px at 10% -10%,#0b3a35 0%,rgba(11,58,53,0) 65%),#061417}
.stars{position:absolute;inset:0;background-image:radial-gradient(1.4px 1.4px at 20px 30px,rgba(255,255,255,.35),transparent),
  radial-gradient(1px 1px at 120px 80px,rgba(255,255,255,.25),transparent),radial-gradient(1.2px 1.2px at 200px 160px,rgba(255,255,255,.2),transparent);
  background-size:260px 220px;opacity:.55;mask-image:linear-gradient(90deg,#000 0%,transparent 55%)}
.text{position:absolute;left:78px;top:72px;width:560px}
.brand{display:flex;align-items:center;gap:22px}
.logo{width:96px;height:96px;border-radius:24px;box-shadow:0 12px 34px rgba(0,0,0,.5),0 0 0 1px rgba(245,185,74,.35)}
h1{font-weight:800;font-size:60px;letter-spacing:-1.5px;line-height:1}
.ar{font-family:Amiri,serif;font-weight:700;font-size:40px;color:#5eead4;margin-top:22px;direction:rtl;text-align:left}
.lead{font-size:27px;line-height:1.4;color:#cfe3dd;margin-top:18px}
.chips{display:flex;flex-wrap:wrap;gap:10px;margin-top:30px}
.chip{font-weight:600;font-size:17px;padding:8px 14px;border-radius:999px;background:rgba(94,234,212,.09);
  border:1px solid rgba(94,234,212,.28);color:#d9f6ef}
.foot{position:absolute;left:78px;bottom:58px;display:flex;align-items:center;gap:16px;font-size:22px;color:#9fbfb7}
.free{font-weight:800;font-size:18px;letter-spacing:1.5px;padding:8px 14px;border-radius:10px;background:#f5b94a;color:#1d1505}
.url{font-weight:600;color:#e8f3ef}
.phone{position:absolute;width:300px;height:519px;border-radius:40px;padding:9px;background:linear-gradient(160deg,#3b5f58,#16302c);
  box-shadow:0 40px 80px rgba(0,0,0,.55),0 0 0 1px rgba(255,255,255,.06) inset}
.phone .screen{width:100%;height:100%;border-radius:32px;overflow:hidden;background:#061417}
.phone img{width:100%;display:block}
.p1{left:680px;top:62px;transform:rotate(-7deg);z-index:2}
.p1 img{margin-top:-8px}
.p2{left:900px;top:104px;transform:rotate(6deg);z-index:1;filter:brightness(.92)}
.glow{position:absolute;left:760px;top:180px;width:420px;height:420px;border-radius:50%;background:rgba(20,184,166,.18);filter:blur(70px)}
</style></head><body>
<div class="stars"></div><div class="glow"></div>
<div class="text">
  <div class="brand">
    <img class="logo" src="${appIcon}" alt="">
    <h1>Within Prayer</h1>
  </div>
  <div class="ar">في رحاب الصلاة</div>
  <div class="lead">Prayer times and adhan for your city, Qibla, Hijri calendar, tasbih and qada.</div>
  <div class="chips"><span class="chip">Adhan alerts</span><span class="chip">Qibla</span><span class="chip">Widgets</span><span class="chip">6 languages</span></div>
</div>
<div class="foot"><span class="free">FREE · NO ADS</span><span class="url">pray.rynex.nl</span></div>
<div class="phone p2"><div class="screen"><img src="${shot("en-qibla.png")}"></div></div>
<div class="phone p1"><div class="screen"><img src="${shot("en-today.png")}"></div></div>
</body></html>`;

const executablePath = [
  process.env.PROGRAMFILES && resolve(process.env.PROGRAMFILES, "Google/Chrome/Application/chrome.exe"),
  process.env["PROGRAMFILES(X86)"] && resolve(process.env["PROGRAMFILES(X86)"], "Microsoft/Edge/Application/msedge.exe"),
].find((path) => path && existsSync(path));

mkdirSync(outDir, { recursive: true });
const browser = await chromium.launch({ executablePath });
try {
  const page = await browser.newPage({ viewport: { width: 1200, height: 630 }, deviceScaleFactor: 1 });
  await page.setContent(html, { waitUntil: "load" });
  await page.evaluate(() => document.fonts.ready);
  const out = resolve(outDir, "share-card.jpg");
  await page.screenshot({ path: out, type: "jpeg", quality: 88 });
  console.log(`share card: ${out}`);
} finally {
  await browser.close();
}
