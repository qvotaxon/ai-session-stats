import { useSingleKeyShortcutsSwitch } from "@/common/preferences/preferences";
import { Switch } from "@/components/ui/switch";
import { SettingsCard, SettingsRow } from "./SettingsCard";

/** The "Single-key shortcuts" preference (WCAG 2.2 SC 2.1.4). It lives in this browser, so it needs no API. */
export const KeyboardCard = () => {
  const { enabled, change } = useSingleKeyShortcutsSwitch();
  return (
    <SettingsCard title="Keyboard">
      <SettingsRow
        controlId="single-key-shortcuts"
        title="Single-key shortcuts"
        description="Turns off every shortcut that is a single key, so typing never triggers one. Ctrl+K and Esc stay on. The choice is kept in this browser."
      >
        <Switch
          id="single-key-shortcuts"
          aria-describedby="single-key-shortcuts-description"
          checked={enabled}
          onCheckedChange={change}
        />
      </SettingsRow>
    </SettingsCard>
  );
};
