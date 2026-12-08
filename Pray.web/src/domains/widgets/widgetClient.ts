import { appClient } from "@/client/appClient";
import type { WidgetCompanionSettings, WidgetCompanionState, WidgetHostCapabilities, WidgetInstanceAssignment, WidgetPreview, WidgetProfile, WidgetProfileDocument, WidgetTemplate } from "./types";

const projectionKey = "widgets.profiles";

export async function createWidgetProfile(template: WidgetTemplate, name: string, previewCapabilities: WidgetHostCapabilities, previewLanguage: "en" | "ar") {
  return appClient.command<{ profile: unknown; document: WidgetProfileDocument; preview?: WidgetPreview }>({
    name: "widgets.createProfile", domain: "widgets", payload: { template, name, previewCapabilities, previewLanguage }, projectionKey,
    projectionData: (data) => (data as { document: WidgetProfileDocument }).document,
  });
}

export async function patchWidgetProfile(id: string, patch: Record<string, unknown>, previewCapabilities?: WidgetHostCapabilities, previewLanguage?: "en" | "ar") {
  return appClient.command<{ profile: unknown; document: WidgetProfileDocument; preview?: WidgetPreview }>({
    name: "widgets.updateProfile", domain: "widgets", payload: { id, patch, previewCapabilities, previewLanguage }, projectionKey,
    projectionData: (data) => (data as { document: WidgetProfileDocument }).document,
  });
}

export async function duplicateWidgetProfile(id: string, name?: string) {
  return appClient.command<{ profile: unknown; document: WidgetProfileDocument }>({
    name: "widgets.duplicateProfile", domain: "widgets", payload: { id, name }, projectionKey,
    projectionData: (data) => (data as { document: WidgetProfileDocument }).document,
  });
}

export async function deleteWidgetProfile(id: string) {
  return appClient.command<{ document: WidgetProfileDocument }>({
    name: "widgets.deleteProfile", domain: "widgets", payload: { id }, projectionKey,
    projectionData: (data) => (data as { document: WidgetProfileDocument }).document,
  });
}

export async function assignWidgetProfile(assignment: WidgetInstanceAssignment) {
  return appClient.command<{ assignment: WidgetInstanceAssignment; document: WidgetProfileDocument }>({
    name: "widgets.assignProfile", domain: "widgets", payload: { assignment }, projectionKey,
    projectionData: (data) => (data as { document: WidgetProfileDocument }).document,
  });
}

export async function getWidgetPreview(profile: WidgetProfile, capabilities: WidgetHostCapabilities, language: "en" | "ar") {
  return appClient.query<WidgetPreview>({
    name: "widgets.getPreview", domain: "widgetPreview", payload: { profileId: profile.id, profile, capabilities, language },
    projectionKey: `widgets.preview.${profile.id}.${profile.revision}.${capabilities.platform}.${capabilities.surface}.${capabilities.family}.${language}`,
  });
}

export async function getWidgetCompanionState() {
  return appClient.query<WidgetCompanionState>({
    name: "widgets.companion.getState", domain: "widgets", payload: {}, projectionKey: "widgets.companion.state",
  });
}

export async function updateWidgetCompanionSettings(patch: Partial<WidgetCompanionSettings> & { expectedRevision?: number }) {
  return appClient.command<{ settings: WidgetCompanionSettings; state: WidgetCompanionState; document: WidgetProfileDocument }>({
    name: "widgets.companion.updateSettings", domain: "widgets", payload: { patch }, projectionKey,
    projectionData: (data) => data.document,
  });
}

export async function openWidgetCompanion() {
  return appClient.command<WidgetCompanionState>({ name: "widgets.companion.open", domain: "widgets", payload: {} });
}

export async function closeWidgetCompanion() {
  return appClient.command<WidgetCompanionState>({ name: "widgets.companion.close", domain: "widgets", payload: {} });
}

export async function beginWidgetCompanionDrag() {
  return appClient.command<{ accepted: boolean }>({ name: "widgets.companion.beginDrag", domain: "widgets", payload: {} });
}

/** A new widget of your own, starting from a Home card. */
export async function createCustomWidget(template: WidgetTemplate, name: string) {
  return appClient.command<{ profile: WidgetProfile; document: WidgetProfileDocument }>({
    name: "widgets.createProfile", domain: "widgets", payload: { template, name }, projectionKey,
    projectionData: (data) => (data as { document: WidgetProfileDocument }).document,
  });
}

export async function updateCustomWidget(id: string, patch: { name?: string; hidden?: string[]; style?: WidgetProfile["style"]; expectedRevision?: number }) {
  return appClient.command<{ profile: WidgetProfile; document: WidgetProfileDocument }>({
    name: "widgets.updateProfile", domain: "widgets", payload: { id, patch }, projectionKey,
    projectionData: (data) => (data as { document: WidgetProfileDocument }).document,
  });
}

/** Android: asks the launcher to put this widget on the home screen. `requested` is false where that isn't possible. */
export async function pinWidget(profileId: string) {
  return appClient.command<{ requested: boolean }>({ name: "widgets.pin", domain: "widgets", payload: { profileId } });
}
