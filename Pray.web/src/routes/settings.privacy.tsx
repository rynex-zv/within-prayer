import { createFileRoute, Link } from "@tanstack/react-router";
import { ExternalLink } from "lucide-react";
import { Card } from "@/components/Card";
import { SettingsHeader } from "@/components/SettingsHeader";
import { nativeBackendReady, platformIntents } from "@/client/applicationClient";
import { useAppLabels } from "@/hooks/useAppLabels";
import policy from "@/privacy-policy.json";
import { useAppStore } from "@/state/appStore";

export const Route = createFileRoute("/settings/privacy")({ component: PrivacyPage });

function PrivacyPage() {
  const t = useAppLabels();
  const language = useAppStore((state) => state.languageObject.code);
  const arabic = language.toLowerCase().split("-")[0] === "ar";
  const content = arabic ? policy.ar : policy.en;
  const publicUrl = `https://pray.rynex.nl/privacy.html${arabic ? "#ar" : ""}`;

  return (
    <div data-selector-name="privacy:page">
      <SettingsHeader title={t("privacyPolicy")} logPage="settings.privacy" />
      <div className="mb-4 flex flex-wrap gap-2">
        <Link to="/settings/about" className="min-h-11 rounded-md border border-border px-3 py-2">{t("about")}</Link>
        <a
          href={publicUrl}
          target="_blank"
          rel="noopener noreferrer"
          onClick={(event) => {
            if (nativeBackendReady()) {
              event.preventDefault();
              void platformIntents.openUrl(publicUrl);
            }
          }}
          className="flex min-h-11 items-center gap-2 rounded-md border border-border px-3 py-2"
        >
          <ExternalLink aria-hidden="true" className="h-4 w-4" />
          {t("openWebsite")}
        </a>
      </div>
      <Card className="space-y-5 leading-relaxed" lang={arabic ? "ar" : "en"} dir={arabic ? "rtl" : "ltr"}>
        <p>{content.intro}</p>
        {content.sections.map(({ heading, body }) => (
          <section key={heading} className="space-y-1">
            <h2 className="text-lg font-semibold">{heading}</h2>
            <p>{body}</p>
          </section>
        ))}
        <p>{content.contact} <a className="font-medium underline" href={`mailto:${policy.email}`}><bdi>{policy.email}</bdi></a></p>
        <p className="text-sm text-muted-foreground">{content.updatedLabel} <time dateTime={policy.updated}><bdi>{policy.updated}</bdi></time></p>
      </Card>
    </div>
  );
}
