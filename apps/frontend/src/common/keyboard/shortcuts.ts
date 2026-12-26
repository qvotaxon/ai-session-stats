/** The shortcuts the help dialog lists. Single-key shortcuts obey the "Single-key shortcuts" preference. */
export interface ShortcutRow {
  keys: string[];
  action: string;
  /** When the shortcut is active. */
  when: "always" | "list" | "tabs" | "single-key";
}

export const WHEN_LABEL: Record<ShortcutRow["when"], string> = {
  always: "Always",
  list: "While the list has focus",
  tabs: "While the tab list or its panel has focus",
  "single-key": "Single-key shortcut",
};

export const SHORTCUT_ROWS: ShortcutRow[] = [
  { keys: ["Ctrl", "K"], action: "Open the command palette", when: "always" },
  { keys: ["Esc"], action: "Close the dialog or palette", when: "always" },
  { keys: ["Enter"], action: "Open the selected item", when: "always" },
  { keys: ["J", "K"], action: "Next or previous item (also the down and up arrows)", when: "list" },
  { keys: ["1", "–", "9"], action: "Switch tabs", when: "tabs" },
  { keys: ["?"], action: "Show this help", when: "single-key" },
  { keys: ["G", "H"], action: "Go to Home", when: "single-key" },
  { keys: ["G", "S"], action: "Go to Sessions", when: "single-key" },
  { keys: ["G", "T"], action: "Go to Trends", when: "single-key" },
  { keys: ["G", ","], action: "Go to Settings", when: "single-key" },
  { keys: ["T"], action: "Toggle light and dark theme", when: "single-key" },
  { keys: ["["], action: "Collapse or expand the sidebar", when: "single-key" },
  { keys: ["/"], action: "Focus the list's search field", when: "single-key" },
];
