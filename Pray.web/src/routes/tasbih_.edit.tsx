import { createFileRoute } from "@tanstack/react-router";
import { ArrowDown, ArrowUp, Trash2 } from "lucide-react";
import { useEffect, useState } from "react";
import { SettingsHeader } from "@/components/SettingsHeader";
import { OptionButtons, SectionBlock, StatusLine } from "@/components/SettingsFormControls";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useTasbih } from "@/domains/tasbih/tasbihClient";
import { Picker } from "@/components/Picker";

/** Editing the Tasbih presets and their phrases, opened from the Edit button on the Tasbih page. */
export const Route = createFileRoute("/tasbih_/edit")({
  component: TasbihEditPage,
});

const repeatModes = ["Continue", "Reset", "None"];

function TasbihEditPage() {
  const t = useAppLabels();
  const { data, invokeSettings, selectPreset } = useTasbih();
  const [status, setStatus] = useState("ready");
  const [newPresetName, setNewPresetName] = useState("");
  const [newItemText, setNewItemText] = useState("");
  const [newItemCount, setNewItemCount] = useState("33");
  if (!data) return null;

  const invoke = (action: string, payload: unknown) => {
    setStatus("saving");
    void invokeSettings(action, payload).then((ok) => setStatus(ok ? "saved" : "error"));
  };

  return (
    <div data-selector-name="settings-tasbih:page" className="flex flex-col gap-3">
      <SettingsHeader title={t("tasbihEditTitle")} backTo="/tasbih" logPage="tasbih.edit" />
      {status !== "ready" ? <StatusLine selectorName="settings-tasbih:status" value={t(`status_${status}`)} /> : null}

      <SectionBlock title={t("tasbihPresets")}>
        <Picker value={data.selectedPresetId} onChange={selectPreset} ariaLabel={t("tasbihPresets")} selectorName="settings-tasbih:preset-picker">
          {data.presets.map((preset) => <option key={preset.id} value={preset.id}>{preset.name}</option>)}
        </Picker>
        <div className="grid min-w-0 grid-cols-1 gap-2 sm:grid-cols-[minmax(0,1fr)_auto]">
          <input
            value={newPresetName}
            dir="auto"
            onChange={(event) => setNewPresetName(event.currentTarget.value)}
            placeholder={t("newPresetName")}
            data-selector-name="settings-tasbih:new-preset-name"
            className="min-h-9 min-w-0 w-full rounded-md border border-input bg-card px-3 py-2 text-sm"
          />
          <button
            type="button"
            onClick={() => {
              invoke("addTasbihPreset", { name: newPresetName.trim() || t("newPresetName") });
              setNewPresetName("");
            }}
            data-selector-name="settings-tasbih:add-preset-from-input"
            className="rounded-md border border-border bg-card px-3 py-2 text-sm font-medium"
          >
            {t("tasbihNewPreset")}
          </button>
        </div>
      </SectionBlock>

      {data.presets.filter((preset) => preset.id === data.selectedPresetId).map((preset) => (
        <SectionBlock key={preset.id} title={preset.name}>
          <DeferredEditableSetting
            label={t("tasbihPresetName")}
            selectorName={`settings-tasbih:preset-name:${preset.id}`}
            value={preset.name}
            onChange={(name) => invoke("updateTasbihPreset", { id: preset.id, name, repeatMode: preset.repeatMode })}
          />
          <OptionButtons
            label={t("repeatMode")}
            value={preset.repeatMode}
            selectorName={`settings-tasbih:repeat:${preset.id}`}
            options={repeatModes.map((id) => ({ id, label: t(`tasbihRepeat_${id}`) }))}
            onChange={(repeatMode) => invoke("updateTasbihPreset", { id: preset.id, name: preset.name, repeatMode })}
          />
          <button
            type="button"
            disabled={data.presets.length <= 1}
            onClick={() => invoke("removeTasbihPreset", { id: preset.id })}
            data-selector-name={`settings-tasbih:remove-preset:${preset.id}`}
            className="self-start rounded-md border border-destructive/40 px-3 py-2 text-sm font-medium text-destructive disabled:cursor-not-allowed disabled:opacity-50"
          >
            {t("tasbihRemovePreset")}
          </button>
          <ol className="flex flex-col gap-2">
          {preset.items.map((item, index) => (
            <li key={`${preset.id}-${index}`} className="grid grid-cols-[auto_minmax(0,1fr)_5rem] items-end gap-2 rounded-md border border-border bg-background p-2">
              <span className="pb-2 text-xs font-semibold tabular-nums text-muted-foreground" dir="ltr">{index + 1}</span>
              <DeferredEditableSetting
                label={t("itemText")}
                selectorName={`settings-tasbih:item-text:${preset.id}:${index}`}
                value={item.text}
                onChange={(text) => invoke("updateTasbihItem", { presetId: preset.id, index, text, targetCount: item.targetCount })}
              />
              <DeferredEditableSetting
                label={t("targetCount")}
                selectorName={`settings-tasbih:item-count:${preset.id}:${index}`}
                value={item.targetCount}
                onChange={(targetCount) => invoke("updateTasbihItem", { presetId: preset.id, index, text: item.text, targetCount: Number(targetCount) || 1 })}
              />
              <div className="col-span-3 flex items-center justify-end gap-1">
                <button type="button" disabled={index === 0} onClick={() => invoke("moveTasbihItem", { presetId: preset.id, index, direction: "up" })} aria-label={t("moveUp")} title={t("moveUp")} data-selector-name={`settings-tasbih:item-up:${preset.id}:${index}`} className="rounded-full p-2 hover:bg-muted disabled:opacity-30">
                  <ArrowUp className="h-4 w-4" />
                </button>
                <button type="button" disabled={index === preset.items.length - 1} onClick={() => invoke("moveTasbihItem", { presetId: preset.id, index, direction: "down" })} aria-label={t("moveDown")} title={t("moveDown")} data-selector-name={`settings-tasbih:item-down:${preset.id}:${index}`} className="rounded-full p-2 hover:bg-muted disabled:opacity-30">
                  <ArrowDown className="h-4 w-4" />
                </button>
                <button type="button" onClick={() => invoke("removeTasbihItem", { presetId: preset.id, index })} aria-label={t("remove")} title={t("remove")} data-selector-name={`settings-tasbih:item-remove:${preset.id}:${index}`} className="rounded-full p-2 text-destructive hover:bg-destructive/10">
                  <Trash2 className="h-4 w-4" />
                </button>
              </div>
            </li>
          ))}
          </ol>
          <div className="grid min-w-0 grid-cols-1 gap-2 sm:grid-cols-[minmax(0,2fr)_minmax(0,1fr)]">
            <input
              value={newItemText}
              dir="auto"
              onChange={(event) => setNewItemText(event.currentTarget.value)}
              placeholder={t("itemText")}
              data-selector-name={`settings-tasbih:new-item-text:${preset.id}`}
              className="min-h-9 min-w-0 w-full rounded-md border border-input bg-card px-3 py-2 text-sm"
            />
            <input
              value={newItemCount}
              onChange={(event) => setNewItemCount(event.currentTarget.value)}
              placeholder={t("targetCount")}
              data-selector-name={`settings-tasbih:new-item-count:${preset.id}`}
              className="min-h-9 min-w-0 w-full rounded-md border border-input bg-card px-3 py-2 text-sm"
              dir="ltr"
            />
          </div>
          <button
            type="button"
            onClick={() => {
              invoke("addTasbihItem", { presetId: preset.id, text: newItemText.trim() || t("itemText"), targetCount: Number(newItemCount) || 33 });
              setNewItemText("");
              setNewItemCount("33");
            }}
            data-selector-name={`settings-tasbih:add-item:${preset.id}`}
            className="rounded-md border border-border bg-card px-3 py-2 text-sm font-medium text-card-foreground"
          >
            {t("tasbihAddPhrase")}
          </button>
        </SectionBlock>
      ))}
    </div>
  );
}

function DeferredEditableSetting({
  label,
  value,
  selectorName,
  onChange,
  className,
}: {
  label: string;
  value: string | number;
  selectorName: string;
  onChange: (value: string) => void;
  className?: string;
}) {
  const [draft, setDraft] = useState(String(value));

  useEffect(() => {
    setDraft(String(value));
  }, [value]);

  const commit = () => {
    if (draft !== String(value)) {
      onChange(draft);
    }
  };

  return (
    <div className={className}>
      <label className="text-sm text-card-foreground">
        <span className="mb-1 block text-xs text-muted-foreground">{label}</span>
        <input
          value={draft}
          dir="auto"
          onChange={(event) => setDraft(event.currentTarget.value)}
          onBlur={commit}
          onKeyDown={(event) => {
            if (event.key === "Enter") {
              event.currentTarget.blur();
            }
          }}
          data-selector-name={selectorName}
          className="min-h-9 w-full rounded-md border border-input bg-card px-3 py-2 text-sm text-card-foreground"
        />
      </label>
    </div>
  );
}
