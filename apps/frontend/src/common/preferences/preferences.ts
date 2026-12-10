import { useEffect } from "react";
import { showToast } from "@/common/toast";
import { useLocalPreference } from "@/lib/localPreference";

export const DENSITY_KEY = "si-density";
export const SIDEBAR_KEY = "si-sidebar";
export const SINGLE_KEY_SHORTCUTS_KEY = "si-single-key-shortcuts";

export const DENSITIES = ["compact", "comfortable"] as const;
export type Density = (typeof DENSITIES)[number];

const SIDEBAR_STATES = ["expanded", "collapsed"] as const;
const SWITCH_STATES = ["on", "off"] as const;

/** Display density, stored locally and applied as `data-density` on the root element. */
export const useDensity = () => {
  const [density, setDensity] = useLocalPreference<Density>(DENSITY_KEY, "compact", DENSITIES);
  return { density, setDensity };
};

/** Sets `data-density` on the root element. Mount once, in the shell. */
export const useApplyDensity = () => {
  const { density } = useDensity();
  useEffect(() => {
    document.documentElement.dataset.density = density;
  }, [density]);
};

export const useSidebarCollapsed = () => {
  const [state, setState] = useLocalPreference(SIDEBAR_KEY, "expanded", SIDEBAR_STATES);
  return {
    collapsed: state === "collapsed",
    setCollapsed: (next: boolean) => setState(next ? "collapsed" : "expanded"),
  };
};

/** The "Single-key shortcuts" preference (WCAG 2.2 SC 2.1.4): on by default; off disables every global single-key shortcut. */
export const useSingleKeyShortcuts = () => {
  const [state, setState] = useLocalPreference(SINGLE_KEY_SHORTCUTS_KEY, "on", SWITCH_STATES);
  return { enabled: state === "on", setEnabled: (next: boolean) => setState(next ? "on" : "off") };
};

/** The preference for a switch that saves at once: `change` stores the choice and confirms it with a toast. */
export const useSingleKeyShortcutsSwitch = () => {
  const { enabled, setEnabled } = useSingleKeyShortcuts();
  const change = (next: boolean) => {
    setEnabled(next);
    showToast("success", `Single-key shortcuts turned ${next ? "on" : "off"}.`);
  };
  return { enabled, change };
};
