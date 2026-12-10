import labelsText from "../../../WithinPrayer.Core/Resources/Geo/display-names.ar.json?raw";

const labels = JSON.parse(labelsText) as { countries: Record<string, string>; names: Record<string, string>;
  originalNames: Record<string, string>; countryCodes: Record<string, string>; order: number[] };
export const geoLanguage = (language = "en") => language.toLowerCase().startsWith("ar") ? "ar" : "en";
export const countryCode = (code = "") => code.trim().toUpperCase();
export const normalizePlaceText = (value: string) => value.normalize("NFKD").replace(/\p{M}/gu, "")
  .replace(/ـ/g, "").replace(/[أإآٱ]/g, "ا").replace(/ى/g, "ي").toLocaleLowerCase().trim();
type NamedPlace = { id?: number | null; countryCode: string; name: string; originalName?: string; displayLanguage?: string };
const idByName = new Map<string, string>();
for (const [id, name] of Object.entries(labels.originalNames)) {
  idByName.set(`${labels.countryCodes[id]}|${normalizePlaceText(name)}`, id);
  if (labels.names[id]) idByName.set(`${labels.countryCodes[id]}|${normalizePlaceText(labels.names[id])}`, id);
}
const labelId = (place: NamedPlace) => place.id ? String(place.id)
  : idByName.get(`${countryCode(place.countryCode)}|${normalizePlaceText(place.name)}`);
const displayNames = new Map<string, Intl.DisplayNames>();
export function countryName(code: string, fallback: string, language: string): string {
  const iso = countryCode(code);
  if (geoLanguage(language) === "ar" && labels.countries[iso]) return labels.countries[iso];
  try {
    if (!displayNames.has(language)) displayNames.set(language, new Intl.DisplayNames([language], { type: "region", fallback: "none" }));
    return displayNames.get(language)!.of(iso) || fallback || iso;
  }
  catch { return fallback || iso; }
}
export function placeName(place: NamedPlace, language: string): string {
  const id = labelId(place);
  if (geoLanguage(language) === "ar") {
    if (place.displayLanguage === "ar") return place.name;
    return (id && labels.names[id]) || place.name;
  }
  return place.originalName || (id && labels.names[id] === place.name && labels.originalNames[id]) || place.name;
}
export function placeMatchRank(place: NamedPlace, query: string, language: string): number {
  const q = normalizePlaceText(query);
  if (!q) return 0;
  const id = labelId(place);
  const names = [place.name, place.originalName, placeName(place, language), id && labels.names[id], id && labels.originalNames[id]]
    .filter((name): name is string => !!name).map(normalizePlaceText);
  if (names.some(name => name === q)) return 0;
  if (names.some(name => name.startsWith(q))) return 1;
  return Number.POSITIVE_INFINITY;
}

const majorRanks = new Map(labels.order.map((id, rank) => [id, rank]));
export const majorPlaceRank = (id?: number | null) => id ? (majorRanks.get(id) ?? Number.MAX_SAFE_INTEGER) : Number.MAX_SAFE_INTEGER;
