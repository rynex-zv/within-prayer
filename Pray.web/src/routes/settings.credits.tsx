import { createFileRoute } from "@tanstack/react-router";
import { AppLink } from "@/components/AppLink";
import { Card } from "@/components/Card";
import { SettingsHeader } from "@/components/SettingsHeader";
import { platformIntents } from "@/client/applicationClient";
import { useAppLabels } from "@/hooks/useAppLabels";
import unicodeLicense from "../../../WithinPrayer.Core/Resources/Geo/unicode-license.txt?raw";

export const Route = createFileRoute("/settings/credits")({ component: CreditsPage });

function CreditsPage() {
  const t = useAppLabels();
  const resources = [
    { name: "GeoNames", description: "geoCreditsDescription", url: "https://www.geonames.org/", licence: "CC BY 4.0", licenceUrl: "https://creativecommons.org/licenses/by/4.0/" },
    { name: "Unicode CLDR", description: "", url: "https://cldr.unicode.org/", licence: "Unicode License v3", licenceUrl: "https://www.unicode.org/license.txt" },
    { name: "OpenStreetMap / Nominatim", description: "osmCreditsDescription", url: "https://www.openstreetmap.org/copyright", licence: "ODbL", licenceUrl: "https://opendatacommons.org/licenses/odbl/1-0/" },
    { name: "Photon / komoot", description: "photonCreditsDescription", url: "https://photon.komoot.io/", licence: "OpenStreetMap / ODbL", licenceUrl: "https://www.openstreetmap.org/copyright" },
    { name: "Adhan CSharp / davidpet86 / stankovski", description: "adhanCreditsDescription", url: "https://github.com/stankovski/adhan-csharp", licence: "MIT", licenceUrl: "https://github.com/stankovski/adhan-csharp/blob/master/LICENSE" },
    { name: "GeoTimeZone / Timezone Boundary Builder", description: "timezoneCreditsDescription", url: "https://github.com/mattjohnsonpint/GeoTimeZone", licence: "MIT / ODbL", licenceUrl: "https://github.com/evansiroky/timezone-boundary-builder" },
    { name: "Noda Time / IANA TZDB", description: "tzdbCreditsDescription", url: "https://nodatime.org/", licence: "Apache 2.0", licenceUrl: "https://www.apache.org/licenses/LICENSE-2.0" },
  ];
  return <div data-selector-name="credits:page">
    <SettingsHeader title={t("thirdPartyCredits")} logPage="settings.credits" />
    <AppLink to="/settings/about" className="mb-4 inline-block min-h-10 rounded-md border border-border px-3 py-2">{t("about")}</AppLink>
    <p className="mb-4 text-sm text-muted-foreground">{t("thirdPartyDescription")}</p>
    <div className="space-y-3">{resources.map(resource => <Card key={resource.name} className="space-y-3">
      <h2 className="text-lg font-semibold">{resource.name}</h2>
      {resource.description ? <p className="text-sm text-muted-foreground">{t(resource.description)}</p> : null}
      <div className="flex flex-wrap gap-3">
        <button type="button" className="min-h-11 rounded-md border border-border px-3 py-2 text-sm" onClick={() => void platformIntents.openUrl(resource.url)}>{t("openWebsite")}</button>
        <button type="button" className="min-h-11 rounded-md border border-border px-3 py-2 text-sm" onClick={() => void platformIntents.openUrl(resource.licenceUrl)}>{resource.licence}</button>
      </div>
      {resource.name === "Unicode CLDR" ? <details className="text-sm text-muted-foreground">
        <summary className="cursor-pointer">Unicode License v3</summary>
        <pre dir="ltr" className="mt-2 whitespace-pre-wrap break-words text-xs">{unicodeLicense}</pre>
      </details> : null}
    </Card>)}</div>
  </div>;
}
