import { existsSync } from "node:fs";
import { mkdir } from "node:fs/promises";
import { resolve } from "node:path";
import { chromium } from "playwright-core";

const origin = "http://127.0.0.1:4373";
const target = resolve(process.argv[2] ?? "../artifacts/store/WithinPrayer/GooglePlay/preview-screenshots");
const screenshots = {
  today: '[data-selector-name="today:location"]',
  qibla: '[data-selector-name="qibla:compass-card"] svg',
  calendar: '[data-selector-name="calendar:page"]',
  tasbih: '[data-selector-name="tasbih:increment"]',
  qada: '[data-selector-name="qada:activity"]',
  widgets: '[data-selector-name="widgets:choose"]',
};
const calendarAndWidgets = process.argv.includes("--calendar-and-widgets");
const todayAndWidgets = process.argv.includes("--today-and-widgets");
const screens = calendarAndWidgets ? ["calendar", "widgets"] : todayAndWidgets ? ["today", "widgets"] : Object.keys(screenshots);

function marker(page, name) {
  return page.locator(`[data-selector-name="${name}"]`);
}

async function verifyPreset(page, screen) {
  if (screen === "today") {
    await assertAboveTabs(page, marker(page, "today:prayer:isha"));
    if (await marker(page, "today:version").count()) throw new Error("Today's version label is still visible.");
  }
  if (screen === "qibla") {
    await marker(page, "qibla:heading:manual").and(page.locator(".bg-card")).waitFor();
    await marker(page, "qibla:filter:night").and(page.locator(".bg-card")).waitFor();
    await marker(page, "qibla:status").and(page.locator(".text-success")).waitFor();
    for (const id of ["sun", "moon", "shadow"]) {
      await assertAboveTabs(page, page.locator(`[data-sky-guide="${id}"]`));
      await assertAboveTabs(page, page.locator(`[data-sky-note="${id}"]`));
    }
    await assertAboveTabs(page, marker(page, "qibla:sky-notes"));
  }
  if (screen === "calendar") {
    await marker(page, "calendar:mode:hijri").and(page.locator('[aria-pressed="true"]')).waitFor();
    await assertAboveTabs(page, marker(page, "calendar:occasion-row:isra_miraj"));
    if (await page.locator('[data-selector-name^="calendar:occasion-row:"]').count() !== 1) {
      throw new Error("The Rajab preset must only show Isra and Mi'raj.");
    }
  }
  if (screen === "tasbih") {
    await page.getByText("40 / 100", { exact: true }).waitFor();
    await assertAboveTabs(page, page.getByText("7 / 33", { exact: true }));
    await assertAboveTabs(page, page.getByText("0 / 34", { exact: true }));
  }
  if (screen === "qada") {
    await assertAboveTabs(page, marker(page, "qada:activity-summary"));
    for (const total of [9, 14, 11, 18, 10]) {
      await assertAboveTabs(page, page.getByText(new RegExp(`^${total}\\s*/\\s*31$`)).first());
    }
  }
  if (screen === "widgets") {
    for (const id of ["NextPrayer", "DateAndPrayer", "CalendarMonth", "Occasions", "MoonPhase", "Fasting", "Tasbih", "QiblaBearing", "Qada"]) {
      await assertAboveTabs(page, marker(page, `widgets:base:${id}`));
    }
    const clipped = await marker(page, "widgets:choose").locator("section").evaluateAll((cards) =>
      cards.filter((card) => card.checkVisibility()
        && (card.scrollWidth > card.clientWidth + 1 || card.scrollHeight > card.clientHeight + 1))
        .map((card) => card.getAttribute("aria-label")),
    );
    if (clipped.length) throw new Error(`The store viewport clips ${clipped.join(", ")}.`);
  }
}

async function assertAboveTabs(page, locator) {
  await locator.waitFor();
  await page.evaluate(() => document.fonts.ready);
  const bar = marker(page, "bottom-tabs");
  const [box, tabs] = await Promise.all([locator.boundingBox(), bar.isVisible().then((visible) => visible ? bar.boundingBox() : null)]);
  if (!box || box.y < 0 || box.y + box.height > (tabs?.y ?? page.viewportSize().height)) {
    throw new Error(`The store viewport cuts off "${await locator.innerText()}".`);
  }
}
const executablePath = [
  process.env.PROGRAMFILES && resolve(process.env.PROGRAMFILES, "Google/Chrome/Application/chrome.exe"),
  process.env["PROGRAMFILES(X86)"] && resolve(process.env["PROGRAMFILES(X86)"], "Microsoft/Edge/Application/msedge.exe"),
].find((path) => path && existsSync(path));

const browser = await chromium.launch({ executablePath, args: ["--autoplay-policy=no-user-gesture-required"] });
try {
  const page = await browser.newPage({
    viewport: { width: 540, height: 960 },
    deviceScaleFactor: 2,
    timezoneId: "Europe/Amsterdam",
    permissions: ["notifications"],
    reducedMotion: "reduce",
  });
  page.on("pageerror", (error) => console.error(error.message));
  const captureTime = new Date();
  captureTime.setUTCHours(14, 0, 0, 0);
  await page.clock.setFixedTime(captureTime);
  await page.goto(`${origin}/preview/settings`);
  const languageSelect = page.getByLabel("Screenshot language");
  await languageSelect.waitFor();
  const build = await page.locator('meta[name="pray-web-version"]').getAttribute("content");
  console.log(`Capturing store previews on ${build}.`);
  const languages = await languageSelect.locator("option").evaluateAll((options) => options.map((option) => option.value));
  for (const language of languages) {
    await page.goto(`${origin}/preview/settings`);
    await languageSelect.selectOption(language);
    const output = resolve(target, language);
    await mkdir(output, { recursive: true });
    for (const screen of screens) {
      const selector = screenshots[screen];
      if (calendarAndWidgets || screen === "today" || screen === "widgets") {
        await page.goto(`${origin}/preview/${screen}`);
      } else {
        await page.locator(`[data-selector-name="tab:${screen}"]`).click();
      }
      try {
        await page.waitForURL((url) => url.pathname === `/preview/${screen}`);
        await page.locator(selector).first().waitFor({ state: "visible", timeout: 20_000 });
        await page.waitForFunction((code) => document.documentElement.lang === code, language);
        await verifyPreset(page, screen);
        const actualBuild = await page.locator('meta[name="pray-web-version"]').getAttribute("content");
        if (actualBuild !== build) throw new Error(`The preview changed from ${build} to ${actualBuild}.`);
      } catch (error) {
        const detail = (await page.locator("body").innerText()).slice(0, 600);
        throw new Error(`${language}/${screen} at ${page.url()}: ${detail}`, { cause: error });
      }
      await page.evaluate(() => document.fonts.ready);
      if (await page.locator('[data-selector-name="today:permission-warning"], [data-selector-name="alerts:sound-blocked"]').first().isVisible()) {
        throw new Error(`${language}/${screen}: a browser permission or sound warning is visible.`);
      }
      const filename = `${language}-${screen}.png`;
      await page.screenshot({ path: resolve(output, filename), animations: "disabled" });
      console.log(`${language}/${filename}`);
    }
    if (calendarAndWidgets && (language === "ar" || language === "en")) {
      await page.goto(`${origin}/preview/lock-widgets`);
      const sample = page.locator(".store-lock-widgets img");
      await sample.evaluate((image) => image.decode());
      await assertAboveTabs(page, page.locator(".store-lock-widgets p"));
      await page.screenshot({ path: resolve(output, `${language}-lock-screen-widgets.png`), animations: "disabled" });
      console.log(`${language}/${language}-lock-screen-widgets.png`);
    }
  }
} finally {
  await browser.close();
}
