import { mkdir } from "node:fs/promises";
import { resolve } from "node:path";
import { chromium } from "playwright-core";

const origin = "http://127.0.0.1:4373";
const output = resolve(process.argv[2] ?? "../artifacts/store/WithinPrayer/GooglePlay/device-screenshots");
const compassOnly = process.argv.includes("--compass-only");
const calendarOnly = process.argv.includes("--calendar-only");
const profiles = [
  { name: "tablet-7", width: 720, height: 1280, scale: 2, screens: ["today", "calendar", "qibla", "tasbih"] },
  { name: "tablet-10", width: 900, height: 1600, scale: 2, screens: ["today", "calendar", "qibla", "tasbih"] },
  { name: "desktop", width: 1920, height: 1080, scale: 1, screens: ["today", "calendar", "qibla", "qada"] },
  { name: "foldable-square", width: 840, height: 840, scale: 2, screens: ["tasbih"] },
  { name: "foldable-wide", width: 1120, height: 840, scale: 2, screens: ["qibla"] },
  { name: "foldable-cover", width: 500, height: 800, scale: 2, screens: ["today"] },
];
const markers = {
  today: '[data-selector-name="today:location"]',
  calendar: '[data-selector-name="calendar:occasion-row:isra_miraj"]',
  qibla: '[data-selector-name="qibla:status"].text-success',
  tasbih: '[data-selector-name="tasbih:increment"]',
  qada: '[data-selector-name="qada:activity-summary"]',
};
const browser = await chromium.launch({
  channel: process.platform === "win32" ? "msedge" : undefined,
  args: ["--autoplay-policy=no-user-gesture-required"],
});
const captureTime = new Date();
captureTime.setUTCHours(14, 0, 0, 0);

async function captureProfile({ name, width, height, scale, screens }) {
  const page = await browser.newPage({
    viewport: { width, height }, deviceScaleFactor: scale, hasTouch: name !== "desktop",
    timezoneId: "Europe/Amsterdam", permissions: ["notifications"], reducedMotion: "reduce",
  });
  try {
    await page.clock.setFixedTime(captureTime);
    await page.goto(`${origin}/preview/settings`);
    const languageSelect = page.getByLabel("Screenshot language");
    await languageSelect.waitFor();
    const languages = await languageSelect.locator("option").evaluateAll((options) => options.map((option) => option.value));
    for (const language of languages) {
      await page.goto(`${origin}/preview/settings`);
      await languageSelect.selectOption(language);
      const directory = resolve(output, language);
      await mkdir(directory, { recursive: true });
      for (const [index, screen] of screens.entries()) {
        if (compassOnly && screen !== "qibla") continue;
        if (calendarOnly && screen !== "calendar") continue;
        await page.goto(`${origin}/preview/${screen}`);
        await page.waitForFunction((code) => document.documentElement.lang === code, language);
        const marker = page.locator(markers[screen]);
        await marker.waitFor({ timeout: 20_000 });
        await page.evaluate(() => document.fonts.ready);
        const box = await marker.boundingBox();
        if (!box || box.y >= height || box.y + box.height <= 0) {
          throw new Error(`${language}/${name}/${screen}: the main content is outside the viewport.`);
        }
        if (screen === "qibla") await page.locator('[data-selector-name="qibla:compass-card"] [data-sky-guide="moon"]').waitFor();
        if (screen === "calendar" && name.startsWith("tablet")) {
          const today = page.locator('[data-selector-name="calendar:today-prayers"]');
          await today.waitFor();
          const todayBox = await today.boundingBox();
          const bottom = await page.locator('[data-selector-name="bottom-tabs"]').isVisible()
            ? (await page.locator('[data-selector-name="bottom-tabs"]').boundingBox()).y : height;
          if (!todayBox || todayBox.y + todayBox.height > bottom || (await today.innerText()).includes("—")) {
            throw new Error(`${language}/${name}: today's complete prayer times must be visible.`);
          }
        }
        if (screen === "tasbih") await page.getByText("40 / 100", { exact: true }).waitFor();
        if (await page.locator('[data-selector-name="today:version"], [data-selector-name="today:permission-warning"], [data-selector-name="alerts:sound-blocked"]').count()) {
          throw new Error(`${language}/${name}/${screen}: unexpected banner.`);
        }
        const suffix = compassOnly ? "-responsive" : calendarOnly ? "-today-prayers" : "";
        const filename = `${language}-${name}-${index + 1}-${screen}${suffix}.png`;
        await page.screenshot({ path: resolve(directory, filename), animations: "disabled" });
        console.log(filename);
      }
    }
  } finally {
    await page.close();
  }
}

try {
  const requested = process.argv.slice(3).filter((argument) => !argument.startsWith("--"));
  const selected = requested.length ? profiles.filter(({ name }) => requested.includes(name)) : profiles;
  for (let index = 0; index < selected.length; index += 2) {
    const results = await Promise.allSettled(selected.slice(index, index + 2).map(captureProfile));
    const failures = results.filter((result) => result.status === "rejected");
    if (failures.length) throw new AggregateError(failures.map(({ reason }) => reason), "Device screenshot capture failed.");
  }
} finally {
  await browser.close();
}
