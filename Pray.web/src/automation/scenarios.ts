import { ScenarioContext, delay, readValue, waitFor } from "./harness";
import { appClient } from "@/client/appClient";
import { automationPlatform } from "./config";
import { WIDGET_EDITOR_ENABLED } from "@/domains/widgets/feature";

export type ScenarioDefinition = {
  id: string;
  name: string;
  documentation: string;
  run: (context: ScenarioContext) => Promise<void>;
};

const applicationRoutes = [
  "/",
  "/calendar",
  "/qibla",
  "/tasbih",
  "/qada",
  "/qada/session",
  "/settings",
  "/settings/theme",
  "/settings/adhan",
  "/settings/notifications",
  "/settings/permissions",
  "/tasbih/edit",
  "/alarm/adhkar",
  "/settings/about",
  ...(WIDGET_EDITOR_ENABLED ? ["/settings/widgets"] : []),
];

/** Today → place name → the location sheet (formerly Settings → Locations). */
async function openLocationSheet(ctx: Parameters<ScenarioDefinition["run"]>[0]): Promise<void> {
  await ctx.navigate("/");
  await ctx.waitForSelector("today:location");
  await ctx.click("today:location", 200);
  await ctx.waitForSelector("locations:country");
}

export const automationScenarios: ScenarioDefinition[] = [
  {
    id: "01-page-contract",
    name: "Every page, text, control name, input value, and navigation",
    documentation: "01-page-contract.md",
    run: async (ctx) => {
      await ctx.navigate("/onboarding");
      ctx.validateVisibleTextAndNames("/onboarding step 1");
      await ctx.click("onboarding:next");
      await ctx.waitForSelector("onboarding:permissions-step");
      ctx.validateVisibleTextAndNames("/onboarding step 2");
      await ctx.click("onboarding:next");
      await ctx.waitForSelector("onboarding:location-step");
      ctx.validateVisibleTextAndNames("/onboarding step 3");
      await ctx.mutateEveryInput("/onboarding step 3");
      await ctx.click("onboarding:back");
      await ctx.waitForSelector("onboarding:permissions-step");
      await ctx.click("onboarding:next");
      await ctx.click("onboarding:next", 250);
      await waitFor(() => window.prayerCompanion?.currentRoute() === "/", "Onboarding did not finish and redirect to Today", 6000);
      await ctx.waitForSelector("today:version");
      ctx.assert(!document.querySelector('[data-selector-name="today:location-choice"]'), "Today still asks for a location after onboarding saved a valid location");
      ctx.step("Completed onboarding navigation and redirect");

      for (const route of applicationRoutes) {
        await ctx.navigate(route);
        ctx.validateVisibleTextAndNames(route);
        await ctx.mutateEveryInput(route);
        if (route === "/") {
          // The location settings live in a sheet opened from the place name on Today.
          await openLocationSheet(ctx);
          await ctx.setValue("locations:country", "NL");
          await ctx.waitForSelector("locations:city");
          await ctx.setValue("locations:city", "Amsterdam");
          ctx.validateVisibleTextAndNames("/ location sheet");
          await ctx.mutateEveryInput("/ location sheet");
          await ctx.click("locations:close", 200);
          // The calculation and Imsak/Iftar sheets opened from Today.
          for (const [opener, sheet] of [["today:calculation-summary", "calculation"], ["today:fasting", "fasting"]] as const) {
            await ctx.navigate("/");
            await ctx.waitForSelector(opener);
            await ctx.click(opener, 200);
            await ctx.waitForSelector(`${sheet}:page`);
            ctx.validateVisibleTextAndNames(`/ ${sheet} sheet`);
            await ctx.click(`${sheet}:close`, 200);
          }
        }
      }
    },
  },
  {
    id: "02-today-calendar",
    name: "User checks prayer times and explores the calendar",
    documentation: "02-today-calendar.md",
    run: async (ctx) => {
      await ctx.navigate("/");
      await ctx.waitForSelector("today:refresh");
      ctx.assert(Boolean(document.querySelector('[data-selector-name="today:prayer-progress"]')), "Prayer progress is missing");
      ctx.assert(document.querySelectorAll('[data-selector-name^="today:timing-remaining:"]').length >= 6, "Prayer remaining times are missing");
      await ctx.click("today:refresh");
      await delay(250);

      // The bell beside a prayer cycles adhan → vibrate → off; three taps bring it back to where it was.
      const bell = await ctx.waitForSelector("today:bell:Dhuhr");
      const startMode = bell.dataset.mode;
      ctx.assert(startMode === "adhan" || startMode === "vibrate" || startMode === "off", `Unknown bell mode ${startMode}`);
      if (startMode !== "off") {
        const seen: string[] = [];
        for (let tap = 0; tap < 3; tap++) {
          await ctx.click("today:bell:Dhuhr", 500);
          seen.push(ctx.element("today:bell:Dhuhr").dataset.mode ?? "");
        }
        ctx.assert(new Set(seen).size === 3 && seen[2] === startMode, `Bell did not cycle back: ${startMode} -> ${seen.join(" -> ")}`);
      }
      ctx.assert(!document.querySelector('[data-selector-name="today:bell:Sunrise"]'), "Sunrise must not have a bell");

      // Tapping the prayer opens its sheet; the time adjustment goes up and back down.
      await ctx.click("today:prayer:Dhuhr", 300);
      await ctx.waitForSelector("prayer:sheet");
      const offsetBefore = ctx.element("prayer:offset").innerText;
      await ctx.click("prayer:offset-increase", 500);
      ctx.assert(ctx.element("prayer:offset").innerText !== offsetBefore, "Prayer time adjustment did not change");
      await ctx.click("prayer:offset-decrease", 500);
      ctx.assert(ctx.element("prayer:offset").innerText === offsetBefore, "Prayer time adjustment did not return");
      await ctx.click("prayer:close", 200);

      await ctx.click("tab:calendar");
      await waitFor(() => window.prayerCompanion?.currentRoute() === "/calendar", "Calendar tab did not navigate");
      for (const selector of ["calendar:previous", "calendar:next", "calendar:view:year", "calendar:view:month", "calendar:view:week", "calendar:view:day", "calendar:mode:hijri", "calendar:mode:gregorian", "calendar:today"]) {
        await ctx.click(selector, 180);
      }
      await ctx.click("calendar:view:month", 180);
      await ctx.click(ctx.findSelector("calendar:day:"));
    },
  },
  {
    id: "03-qibla-location",
    name: "User changes location and verifies Qibla modes",
    documentation: "03-qibla-location.md",
    run: async (ctx) => {
      await openLocationSheet(ctx);
      await ctx.setValue("locations:country", "NL");
      await ctx.waitForSelector("locations:city");
      await ctx.setValue("locations:city", "Amsterdam");
      const city = ctx.element("locations:city") as HTMLSelectElement;
      const alternateCity = Array.from(city.options).find((option) => option.value !== city.value)?.value;
      ctx.assert(alternateCity, "No alternate city is available");
      await ctx.setAndRestore("locations:city", alternateCity!);
      await ctx.navigate("/qibla");
      for (const prefix of ["qibla:heading:", "qibla:reading:", "qibla:filter:"]) {
        const controls = Array.from(document.querySelectorAll<HTMLElement>(`[data-selector-name^="${prefix}"]`));
        ctx.assert(controls.length >= 2, `Expected options for ${prefix}`);
        for (const control of controls) {
          control.click();
          await delay(120);
        }
      }
      const mapMode = Array.from(document.querySelectorAll<HTMLElement>('[data-selector-name^="qibla:reading:"]')).find((element) => /map/i.test(element.dataset.selectorName ?? ""));
      mapMode?.click();
      await delay(180);
      await ctx.click("qibla:map:zoom-in");
      await ctx.click("qibla:map:zoom-out");
    },
  },
  {
    id: "04-theme-localization",
    name: "User personalizes language, theme, accent, and text size",
    documentation: "04-theme-localization.md",
    run: async (ctx) => {
      await ctx.navigate("/settings/theme");
      await ctx.setAndRestore("theme:language", alternateOption("theme:language"));
      for (const selector of ["theme:mode:light", "theme:mode:dark", "theme:mode:system", "theme:accent:green", "theme:accent:teal", "theme:text-size:decrease", "theme:text-size:increase"]) {
        await ctx.click(selector, 160);
      }
      await ctx.waitForSelector("theme:clock-format:12h");
      for (const selector of ["theme:clock-format:12h", "theme:clock-format:24h"]) await ctx.click(selector, 300);
      ctx.assert(document.documentElement.lang.length > 0, "Document language was not applied");
      ctx.assert(["ltr", "rtl"].includes(document.documentElement.dir), "Document direction is invalid");
    },
  },
  {
    id: "05-tasbih-workflow",
    name: "User creates, edits, orders, uses, and removes a Tasbih preset",
    documentation: "05-tasbih-workflow.md",
    run: async (ctx) => {
      // The presets are edited from the Edit button on the Tasbih page.
      await ctx.navigate("/tasbih");
      await ctx.waitForSelector("tasbih:edit");
      await ctx.click("tasbih:edit", 200);
      await waitFor(() => window.prayerCompanion?.currentRoute() === "/tasbih/edit", "Tasbih Edit did not open /tasbih/edit");
      await ctx.setValue("settings-tasbih:new-preset-name", "Automation preset");
      await ctx.click("settings-tasbih:add-preset-from-input", 350);
      const removeSelector = ctx.findSelector("settings-tasbih:remove-preset:");
      const id = removeSelector.split(":").at(-1)!;
      await ctx.setValue(`settings-tasbih:preset-name:${id}`, "Automation renamed");
      await ctx.setValue(`settings-tasbih:repeat:${id}`, "Reset");
      await ctx.setValue(`settings-tasbih:new-item-text:${id}`, "Automation item");
      await ctx.setValue(`settings-tasbih:new-item-count:${id}`, "7");
      await ctx.click(`settings-tasbih:add-item:${id}`, 300);
      await ctx.waitForSelector(`settings-tasbih:item-text:${id}:1`);
      await ctx.setValue(`settings-tasbih:item-text:${id}:1`, "Automation edited item");
      await ctx.setValue(`settings-tasbih:item-count:${id}:1`, "9");
      await ctx.click(`settings-tasbih:item-up:${id}:1`, 220);
      await ctx.click(`settings-tasbih:item-down:${id}:0`, 220);
      await ctx.click(`settings-tasbih:item-remove:${id}:1`, 250);
      await ctx.navigate("/tasbih");
      await ctx.click("tasbih:increment");
      await ctx.click("tasbih:increment");
      await ctx.click("tasbih:reset");
      // The old Settings address still leads to the editor.
      await window.prayerCompanion?.navigate("/settings/tasbih");
      await waitFor(() => window.prayerCompanion?.currentRoute() === "/tasbih/edit", "/settings/tasbih did not lead to /tasbih/edit");
      await ctx.waitForSelector(`settings-tasbih:remove-preset:${id}`);
      await ctx.click(`settings-tasbih:remove-preset:${id}`, 300);
      ctx.assert(!document.body.innerText.includes("Automation renamed"), "Temporary Tasbih preset was not removed");
    },
  },
  {
    id: "06-notification-reminder",
    name: "User configures and removes an Adhan notification reminder",
    documentation: "06-notification-reminder.md",
    run: async (ctx) => {
      await ctx.navigate("/settings/notifications");
      await ctx.click("notifications:vibration", 220);
      await ctx.click("notifications:vibration", 220);
      await ctx.setAndRestore("notifications:minutes-before", String(Number(readValue("notifications:minutes-before") ?? 0) + 1));
      await ctx.click("notifications:reminder-add", 300);
      const valueSelector = ctx.findLastSelector("notifications:reminder-value:");
      const index = valueSelector.split(":").at(-1)!;
      await ctx.setValue(valueSelector, "12");
      await ctx.setValue(`notifications:reminder-unit:${index}`, alternateOption(`notifications:reminder-unit:${index}`));
      await ctx.setValue(`notifications:reminder-direction:${index}`, alternateOption(`notifications:reminder-direction:${index}`));
      await ctx.setValue(`notifications:reminder-alert:${index}`, alternateOption(`notifications:reminder-alert:${index}`));
      await ctx.click(`notifications:reminder-remove:${index}`, 300);
      ctx.assert(!document.querySelector(`[data-selector-name="notifications:reminder-value:${index}"]`), "Temporary notification reminder was not removed");
    },
  },
  {
    id: "07-alarm-reminder",
    name: "User creates, edits, toggles, and removes an alarm reminder",
    documentation: "07-alarm-reminder.md",
    run: async (ctx) => {
      // The adhkar are edited from the adhan screen; the old Settings address leads there too.
      await ctx.navigate("/alarm");
      await ctx.waitForSelector("alarm:edit-adhkar");
      await ctx.click("alarm:edit-adhkar", 200);
      await waitFor(() => window.prayerCompanion?.currentRoute() === "/alarm/adhkar", "Edit adhkar did not open /alarm/adhkar");
      await window.prayerCompanion?.navigate("/settings/alarms");
      await waitFor(() => window.prayerCompanion?.currentRoute() === "/alarm/adhkar", "/settings/alarms did not lead to /alarm/adhkar");
      await ctx.waitForSelector("alarms:preview");
      const builtIn = ctx.findSelector("alarms:built-in:");
      await ctx.click(builtIn, 220);
      await ctx.click(builtIn, 220);
      await ctx.setValue("alarms:new-reminder-text", "Automation alarm reminder");
      await ctx.click("alarms:add-reminder-from-input", 300);
      const toggle = ctx.findSelector("alarms:user-toggle:new-");
      const id = toggle.split(":").slice(2).join(":");
      await ctx.click(toggle, 220);
      await ctx.setValue(`alarms:reminder-text:${id}`, "Automation alarm edited");
      await ctx.click(`alarms:remove:${id}`, 300);
      ctx.assert(!document.body.innerText.includes("Automation alarm edited"), "Temporary alarm reminder was not removed");
    },
  },
  {
    id: "08-adhan-settings",
    name: "User adjusts Adhan calculation and fasting reminder settings",
    documentation: "08-adhan-settings.md",
    run: async (ctx) => {
      await openLocationSheet(ctx);
      const country = document.querySelector<HTMLSelectElement>('[data-selector-name="locations:country"]');
      const netherlands = Array.from(country?.options ?? []).find((option) => option.value.toLowerCase() === "nl")?.value;
      if (netherlands) await ctx.setValue("locations:country", netherlands);
      await ctx.setValue("locations:city", "Amsterdam");
      ctx.assert(readValue("locations:latitude") === "52.3676", "Amsterdam latitude did not resolve to the shared catalog value");
      ctx.assert(readValue("locations:longitude") === "4.9041", "Amsterdam longitude did not resolve to the shared catalog value");
      await ctx.navigate("/settings/theme");
      await ctx.waitForSelector("theme:clock-format:24h");
      await ctx.click("theme:clock-format:24h", 300);
      // The calculation method lives in a sheet opened from the method summary on Today.
      await ctx.navigate("/");
      await ctx.waitForSelector("today:calculation-summary");
      await ctx.click("today:calculation-summary", 200);
      await ctx.waitForSelector("adhan:method");
      ctx.assert(ctx.element("adhan:calculation-engine").textContent!.trim().length > 0, "Calculation sheet did not identify the shared calculation engine");
      const before = await queryTodayProjection();
      ctx.step("Shared prayer inputs: Amsterdam NL, 52.3676, 4.9041, Auto, Shafi, MiddleOfTheNight, 24h");
      ctx.step(`Shared prayer snapshot: ${before.todayTimings.map((item) => `${item.id}=${item.time}`).join(", ")}`);
      const originalMethod = readValue("adhan:method");
      ctx.assert(originalMethod, "Calculation method is empty");
      const alternateMethod = alternateOption("adhan:method");
      await ctx.setValue("adhan:method", alternateMethod);
      const after = await queryTodayProjection();
      ctx.assert(before.todayTimings.some((item, index) => item.time !== after.todayTimings[index]?.time), `Changing calculation method ${originalMethod} -> ${alternateMethod} did not change any prayer time`);
      await waitFor(
        () => after.todayTimings.every((item) => document.querySelector(`[data-selector-name="today:prayer:${item.id}"]`)?.textContent?.includes(item.time) ?? true),
        "Today behind the calculation sheet kept showing the old prayer times",
      );
      await ctx.setValue("adhan:method", originalMethod!);
      const restored = await queryTodayProjection();
      ctx.assert(restored.calculation.selectedMethod === originalMethod, `Persisted calculation method was ${restored.calculation.selectedMethod}, expected ${originalMethod}`);
      ctx.assert(
        before.todayTimings.every((item, index) => item.time === restored.todayTimings[index]?.time),
        "Prayer times did not return to the original values after restoring the calculation method",
      );
      for (const method of ["Jafari", "Tehran"]) {
        const methodOption = Array.from(document.querySelector<HTMLSelectElement>('[data-selector-name="adhan:method"]')?.options ?? [])
          .find((option) => option.value === method);
        ctx.assert(methodOption, `${method} is missing from the calculation-method options`);
        await ctx.setValue("adhan:method", method);
        const projection = await queryTodayProjection();
        ctx.assert(projection.calculation.selectedMethod === method, `${method} was not persisted as the selected method`);
        ctx.assert(projection.todayTimings.length === 6, `${method} returned ${projection.todayTimings.length} prayer times instead of 6`);
        ctx.assert(projection.todayTimings.every((item) => /^\d{2}:\d{2}$/.test(item.time)), `${method} returned a blank or malformed prayer time`);
      }
      await ctx.setValue("adhan:method", originalMethod!);
      for (const selector of ["adhan:madhhab", "adhan:high-latitude"]) await ctx.setAndRestore(selector, alternateOption(selector));
      await ctx.click("calculation:close", 200);
      await ctx.navigate("/settings/adhan");
      await ctx.setAndRestore("adhan:volume", alternateNumeric("adhan:volume"));
      // Imsak and Iftar open from their times on Today.
      await ctx.navigate("/");
      await ctx.waitForSelector("today:fasting");
      await ctx.click("today:fasting", 200);
      await ctx.waitForSelector("adhan:imsak-advance-increase");
      const advance = Number(ctx.element("adhan:imsak-advance").textContent!.match(/d+/)?.[0]);
      await ctx.click("adhan:imsak-advance-increase", 300);
      ctx.assert(Number(ctx.element("adhan:imsak-advance").textContent!.match(/d+/)?.[0]) === advance + 1, "Imsak advance did not go up by one minute");
      await ctx.click("adhan:imsak-advance-decrease", 300);
      await ctx.click("adhan:imsak-reminder:add", 300);
      const value = ctx.findLastSelector("adhan:imsak-reminder:value:");
      const index = value.split(":").at(-1)!;
      await ctx.setValue(value, "11");
      await ctx.setValue(`adhan:imsak-reminder:direction:${index}`, alternateOption(`adhan:imsak-reminder:direction:${index}`));
      await ctx.click(`adhan:imsak-reminder:remove:${index}`, 300);
      ctx.assert(!document.querySelector(`[data-selector-name="${value}"]`), "Temporary Imsak reminder was not removed");
      await ctx.click("fasting:close", 200);
    },
  },
  {
    id: "09-settings-about-navigation",
    name: "User opens every Settings page and saves the About URL",
    documentation: "09-settings-about-navigation.md",
    run: async (ctx) => {
      const rows: [string, string][] = [
        ["themeDiagnostics", "/settings/theme"], ["adhanSounds", "/settings/adhan"],
        ["notifications", "/settings/notifications"], ["permissions", "/settings/permissions"], ["about", "/settings/about"],
      ];
      for (const [key, route] of rows) {
        await ctx.navigate("/settings");
        await ctx.click(`settings:row:${key}`);
        await waitFor(() => window.prayerCompanion?.currentRoute() === route, `${key} did not navigate to ${route}`);
      }
      // Home is edited in place: its Edit button opens the editor, Done closes it; the old address opens it too.
      await ctx.navigate("/");
      await ctx.waitForSelector("home:edit");
      await ctx.click("home:edit", 200);
      await ctx.waitForSelector("settings:home");
      await ctx.click("home:done", 200);
      await waitFor(() => !document.querySelector('[data-selector-name="settings:home"]'), "Done did not close the Home editor");
      await window.prayerCompanion?.navigate("/settings/home");
      await ctx.waitForSelector("settings:home");
      await ctx.click("home:done", 200);
      await ctx.navigate("/settings/about");
      await waitFor(() => Boolean(document.querySelector('[data-selector-name="about:download-native-app"], [data-selector-name="about:download-native-app-status"]')), "About did not expose a device download state");
      const original = readValue("about:remote-web-url");
      ctx.assert(original, "About remote URL is empty");
      await ctx.click("about:save-remote-web-url", 300);
      await ctx.waitForSelector("about:pull-remote-status");
      ctx.assert(ctx.element("about:pull-remote-status").innerText.trim().length > 0, "About URL save produced no status");
    },
  },
  {
    id: "10-platform-operations",
    name: "System operations acknowledge promptly and report truthful completion",
    documentation: "10-platform-operations.md",
    run: async (ctx) => {
      const browserOnlyFailure = automationPlatform() === "web" ? "failed" as const : "completed" as const;
      const operations: Array<{ name: string; domain: string; payload?: Record<string, unknown>; completion?: "completed" | "failed" }> = [
        { name: "external.openEmail", domain: "external", payload: { to: "rynex@rynex.nl" } },
        { name: "external.call", domain: "external", payload: { number: "+31610331734" } },
        { name: "external.openUrl", domain: "external", payload: { url: "https://pray.rynex.nl/" } },
        { name: "external.reportIssue", domain: "external" },
        { name: "adhan.sound.addCustom", domain: "adhan", completion: browserOnlyFailure },
        { name: "alarm.test", domain: "alarm", completion: browserOnlyFailure },
        { name: "notification.test", domain: "notification", completion: browserOnlyFailure },
        { name: "notification.testQada", domain: "notification", completion: browserOnlyFailure },
        { name: "permissions.request", domain: "permissions", payload: { id: "not-a-permission" }, completion: "failed" },
      ];
      for (const operation of operations) {
        const operationId = crypto.randomUUID();
        let completion: { type: string; payload?: unknown } | undefined;
        const unsubscribe = appClient.subscribe((event) => {
          const payload = event.payload as { operationId?: string } | undefined;
          if (payload?.operationId === operationId) completion = event;
        });
        const started = performance.now();
        const result = await appClient.command<{ accepted: boolean; status: string; operationId: string }>({
          name: operation.name,
          domain: operation.domain,
          payload: { ...operation.payload, operationId },
        });
        const acknowledgedMs = performance.now() - started;
        ctx.assert(result.ok, `${operation.name} acknowledgement failed`);
        if (!result.ok) {
          unsubscribe();
          continue;
        }
        ctx.assert(result.data.accepted === true && result.data.status === "pending", `${operation.name} returned a fake success instead of a pending acknowledgement`);
        ctx.assert(result.data.operationId === operationId, `${operation.name} changed the operation id`);
        ctx.assert(acknowledgedMs < 300, `${operation.name} acknowledgement took ${Math.round(acknowledgedMs)} ms`);
        await waitFor(() => completion !== undefined, `${operation.name} did not publish completion`, 4000);
        const expectedType = operation.completion === "failed" ? "platform.operation.failed" : "platform.operation.completed";
        ctx.assert(completion?.type === expectedType, `${operation.name} completion was ${completion?.type ?? "missing"}`);
        unsubscribe();
        ctx.step(`${operation.name} acknowledged in ${Math.round(acknowledgedMs)} ms and completed asynchronously`);
      }
      const api = window.prayerCompanion;
      ctx.assert(api ? await api.navigate("/alarm") : false, "Inactive alarm route navigation was rejected");
      await waitFor(() => window.prayerCompanion?.currentRoute() === "/alarm", "Inactive alarm route did not stay on the Alarm page", 4000);
      await waitFor(() => window.prayerCompanion?.inspect().selectors.some((selector) => selector.name === "alarm:inactive") === true, "Inactive alarm page did not expose its empty state", 4000);
      ctx.step("Inactive /alarm route stayed on the React Alarm page and exposed its empty state");
    },
  },
  ...(WIDGET_EDITOR_ENABLED ? [{
    id: "12-widget-editor",
    name: "User creates, previews, edits, restores, and deletes a widget profile",
    documentation: "12-widget-editor.md",
    run: async (ctx: ScenarioContext) => {
      await ctx.navigate("/settings/widgets");
      await ctx.waitForSelector("widgets:preview-canvas");
      const before = (ctx.element("widgets:profile") as HTMLSelectElement).options.length;
      await ctx.click("widgets:create", 300);
      await waitFor(() => (ctx.element("widgets:profile") as HTMLSelectElement).options.length === before + 1, "Widget profile was not created");
      await ctx.setValue("widgets:name", "Automation widget");
      await ctx.setValue("widgets:density", "Detailed");
      await ctx.setValue("widgets:platform", "Ios");
      await ctx.setValue("widgets:family", "Rectangular");
      await ctx.setValue("widgets:language", "ar");
      await ctx.click("widgets:projection:location", 50);
      await ctx.click("widgets:projection:hijriDate", 50);
      await ctx.click("widgets:projection:gregorianDate", 50);
      await ctx.click("widgets:projection:locationSource", 50);
      await ctx.click("widgets:privacy-location", 50);
      await ctx.click("widgets:privacy-source", 50);
      await ctx.click("widgets:auto-contrast", 150);
      await ctx.waitForSelector("widgets:overflow");
      ctx.assert((ctx.element("widgets:save") as HTMLButtonElement).disabled, "Overflowing widget profile could still be saved");
      ctx.step("Overflow prevented profile save");
      await ctx.setValue("widgets:family", "Large");
      await waitFor(() => !(ctx.element("widgets:save") as HTMLButtonElement).disabled, "Valid large preview did not enable save");
      await ctx.click("widgets:save", 350);
      await ctx.click("widgets:restore", 300);
      await ctx.click("widgets:delete", 300);
      await waitFor(() => (ctx.element("widgets:profile") as HTMLSelectElement).options.length === before, "Widget profile was not deleted");
    },
  } satisfies ScenarioDefinition] : []),
];

async function queryTodayProjection(): Promise<{ todayTimings: { id: string; time: string }[]; calculation: { selectedMethod: string; effectiveMethod: string } }> {
  const result = await appClient.query<{ todayTimings: { id: string; time: string }[]; calculation: { selectedMethod: string; effectiveMethod: string } }>({
    name: "today.getSnapshot",
    domain: "today",
    projectionKey: "today.snapshot",
    ifRevision: 0,
  });
  if (!result.ok) throw new Error(`Could not read Today projection: ${result.error.message}`);
  return result.data;
}

function alternateOption(selectorName: string): string {
  const element = document.querySelector<HTMLSelectElement>(`[data-selector-name="${CSS.escape(selectorName)}"]`);
  if (!element) throw new Error(`Missing select ${selectorName}`);
  const option = Array.from(element.options).find((item) => !item.disabled && item.value !== element.value);
  if (!option) throw new Error(`No alternate option for ${selectorName}`);
  return option.value;
}

function alternateNumeric(selectorName: string): string {
  const element = document.querySelector<HTMLInputElement>(`[data-selector-name="${CSS.escape(selectorName)}"]`);
  if (!element) throw new Error(`Missing numeric input ${selectorName}`);
  const current = Number(element.value || 0);
  const max = element.max === "" ? current + 1 : Number(element.max);
  return String(current < max ? current + 1 : current - 1);
}
