// The frontend update owns its complete UI translation catalog. The installed
// backend supplies the user's language choice, never the UI's translation keys.
export function resolveInterfaceLabels(code: string, bundles: Record<string,Record<string,string>>): Record<string,string> {
  const language=(code||'en').toLowerCase().split(/[-_]/)[0];
  return bundles[language] ?? bundles.en;
}
