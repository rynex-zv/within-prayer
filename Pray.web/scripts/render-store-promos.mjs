import { readFile, readdir } from "node:fs/promises";
import { resolve } from "node:path";
import { chromium } from "playwright-core";

const root = resolve(process.argv[2] ?? "../artifacts/store/WithinPrayer/GooglePlay/preview-screenshots");
const copy = {
  en: ["Within Prayer", "Make time for prayer", "Local prayer times and adhan reminders", "Find the Qibla", "A compass and map for the direction of the Kaaba"],
  ar: ["في رحاب الصلاة - رفيق المسلم", "نظّم يومك حول الصلاة", "مواقيت الصلاة وتنبيهات الأذان حسب مدينتك", "اعرف اتجاه القبلة", "بوصلة وخريطة لاتجاه الكعبة"],
  fr: ["Within Prayer", "Organisez vos prières", "Horaires locaux et rappels de l’adhan", "Trouvez la qibla", "Une boussole et une carte pour vous orienter vers la Kaaba"],
  tr: ["Within Prayer", "Namaza vakit ayırın", "Yerel namaz vakitleri ve ezan hatırlatmaları", "Kıbleyi bulun", "Kâbe yönü için pusula ve harita"],
  es: ["Within Prayer", "Haz tiempo para la oración", "Horarios locales y recordatorios del adhan", "Encuentra la alquibla", "Brújula y mapa para orientarte hacia la Kaaba"],
  id: ["Within Prayer", "Luangkan waktu untuk salat", "Jadwal salat setempat dan pengingat azan", "Temukan arah kiblat", "Kompas dan peta untuk mengetahui arah Ka’bah"],
};

const css = `
  *{box-sizing:border-box}
  body{margin:0;color:#f8f2e3;background:#061d23;font-family:"Segoe UI",Arial,sans-serif}
  main{position:relative;isolation:isolate;overflow:hidden;width:100vw;height:100vh;
    background:radial-gradient(ellipse at 86% 85%,#154c46 0,transparent 58%),linear-gradient(145deg,#04151b,#0d3036)}
  .brand{color:#99dac6;font-size:23px;font-weight:650;margin:0 0 25px}
  h1{font-size:58px;line-height:1.04;letter-spacing:-.03em;margin:0;text-wrap:balance}
  .detail{font-size:23px;line-height:1.4;color:#cae2d9;margin:20px 0 0;text-wrap:balance}
  .phone{background:#031115;border:2px solid #498176;border-radius:20px;padding:6px;box-shadow:0 18px 34px #0007;line-height:0}
  .phone img{width:100%;height:auto;border-radius:13px;display:block}
  .feature{display:flex;align-items:center;padding:56px 66px}
  .feature .copy{width:49%;max-width:435px}
  .feature .phone{position:absolute;width:203px}
  .feature .second{right:53px;top:66px}
  .feature .first{right:225px;top:46px}
  .gallery{display:flex;align-items:center;flex-direction:column;text-align:center;padding:100px 72px 0}
  .gallery .brand{font-size:36px;margin-bottom:34px}
  .gallery h1{font-size:97px}
  .gallery .detail{font-size:42px;max-width:890px;margin:26px auto 57px}
  .gallery .phone{width:730px;padding:14px;border:3px solid #498176;border-radius:46px;box-shadow:0 34px 80px #0008}
  .gallery .phone img{border-radius:29px}
  [dir=rtl] h1{letter-spacing:normal;font-family:Arial,sans-serif}
`;

const browser = await chromium.launch({ channel: process.platform === "win32" ? "msedge" : undefined });
try {
  const page = await browser.newPage();
  for (const directory of await readdir(root, { withFileTypes: true })) {
    const lang = directory.name;
    if (!directory.isDirectory() || !Object.hasOwn(copy, lang)) continue;
    const folder = resolve(root, lang);
    const [brand, headline, detail, qiblaTitle, qiblaDetail] = copy[lang];
    const img = async (screen) => `data:image/png;base64,${(await readFile(resolve(folder, `${lang}-${screen}.png`))).toString("base64")}`;
    const [today, qibla, calendar] = await Promise.all([img("today"), img("qibla"), img("calendar")]);
    const phone = (source, extra = "") => `<div class="phone ${extra}"><img alt="" src="${source}"></div>`;
    const block = (title, description) => `<div class="copy" dir="${lang === "ar" ? "rtl" : "ltr"}"><p class="brand">${brand}</p><h1>${title}</h1><p class="detail">${description}</p></div>`;
    const render = async (kind, width, height, contents) => {
      await page.setViewportSize({ width, height });
      await page.setContent(`<meta charset="utf-8"><style>${css}</style><main class="${kind}">${contents}</main>`);
      await page.evaluate(() => document.fonts.ready);
      await page.screenshot({ path: resolve(folder, `${lang}-promo-${kind}.png`), animations: "disabled" });
    };
    await render("feature", 1024, 500, `${block(headline, detail)}${phone(calendar, "second")}${phone(today, "first")}`);
    await render("gallery", 1080, 1920, `${block(qiblaTitle, qiblaDetail)}${phone(qibla)}`);
    console.log(`${lang}: feature graphic and Qibla promo`);
  }
} finally {
  await browser.close();
}
