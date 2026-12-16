/**
 * Language addresses for search engines: https://pray.rynex.nl/ar/qibla is the Arabic Qibla page, /qibla the
 * English one. Google lists each language only under its own address (with hreflang links between them).
 *
 * Inside a site folder (GitHub Pages: /within-prayer/ar/qibla) the prefix comes right after the folder.
 * The router never sees the prefix: `languageRewrite` strips it from incoming addresses and puts the address
 * language back on the ones the app shows. Someone who arrives on /ar/... before choosing a language gets Arabic
 * (onboarding starts in it); someone who already chose a language keeps theirs, and the address follows the app.
 */
import type { LocationRewrite } from "@tanstack/react-router";
import { interfaceLanguages } from "@/state/appStore";
import { pathInSite } from "@/siteBase";

/** English lives at the root (also the x-default for Google). */
export const ROOT_LANGUAGE = "en";
const codes = interfaceLanguages.map((language) => language.code);
const prefix = new RegExp(`^/(${codes.join("|")})(?=/|$)`, "i");

/** Splits "/ar/qibla" into ["ar", "/qibla"]; an address without a language prefix gives [undefined, itself]. */
export function splitLanguagePath(pathname: string): [string | undefined, string] {
  const match = prefix.exec(pathname);
  if (!match) return [undefined, pathname];
  return [match[1].toLowerCase(), pathname.slice(match[0].length) || "/"];
}

/** The address of `path` in `language`: languagePath("ar", "/qibla") is "/ar/qibla"; English has no prefix. */
export function languagePath(language: string, path: string): string {
  return language === ROOT_LANGUAGE ? path : `/${language}${path === "/" ? "/" : path}`;
}

const webPage = typeof window !== "undefined" && !window.mauiWebber
  && (window.location.protocol === "http:" || window.location.protocol === "https:");

/** The language the page was opened in by address (e.g. "ar" for /ar/qibla), or undefined. */
export const openedInLanguage: string | undefined = webPage ? splitLanguagePath(pathInSite(window.location.pathname))[0] : undefined;

/** The prefix shown in the address bar; follows the app language once the page was opened in a language. */
let addressLanguage = openedInLanguage;

export function addressLanguageFor(appLanguage: string) {
  if (openedInLanguage) addressLanguage = appLanguage;
}

export function currentAddressLanguage(): string | undefined {
  return addressLanguage;
}

export const languageRewrite: LocationRewrite = {
  input: ({ url }) => {
    const [language, rest] = splitLanguagePath(url.pathname);
    if (language) url.pathname = rest;
    return url;
  },
  output: ({ url }) => {
    if (addressLanguage && !splitLanguagePath(url.pathname)[0]) url.pathname = languagePath(addressLanguage, url.pathname);
    return url;
  },
};
