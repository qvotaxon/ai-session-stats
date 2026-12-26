import { Outlet, useNavigate, useRouterState } from "@tanstack/react-router";
import { Keyboard, PanelLeftClose, PanelLeftOpen, Rows3, SunMoon, ToggleRight } from "lucide-react";
import { useState } from "react";
import { useGlobalShortcuts } from "@/common/keyboard/useGlobalShortcuts";
import {
  useApplyDensity,
  useDensity,
  useSidebarCollapsed,
  useSingleKeyShortcutsSwitch,
} from "@/common/preferences/preferences";
import { useTheme } from "@/common/theme/useTheme";
import { ConsentPrompt } from "@/features/usage-history/components/ConsentPrompt";
import { WhatsNewDialog } from "@/features/whats-new/WhatsNewDialog";
import { useMediaQuery } from "@/lib/useMediaQuery";
import { CommandPalette, type PaletteAction } from "./CommandPalette";
import { ALL_NAV_ITEMS, resolveLocation } from "./navItems";
import { ShortcutHelpDialog } from "./ShortcutHelpDialog";
import { Sidebar } from "./Sidebar";
import { TopBar } from "./TopBar";

/** Below 900 px the sidebar collapses to icons (docs/design-system/foundations.md). */
const NARROW_QUERY = "(max-width: 899px)";

export const AppLayout = () => {
  useApplyDensity();
  const navigate = useNavigate();
  const pathname = useRouterState({ select: (state) => state.location.pathname });
  const { active, breadcrumb } = resolveLocation(pathname);

  const { setTheme } = useTheme();
  const { density, setDensity } = useDensity();
  const { collapsed: storedCollapsed, setCollapsed } = useSidebarCollapsed();
  const { enabled: singleKeyEnabled, change: changeSingleKey } = useSingleKeyShortcutsSwitch();
  const narrow = useMediaQuery(NARROW_QUERY);

  const [paletteOpen, setPaletteOpen] = useState(false);
  const [helpOpen, setHelpOpen] = useState(false);
  // True until the consent prompt says otherwise: it comes before "what is new".
  const [consentHolds, setConsentHolds] = useState(true);

  // A dialog never stacks on another dialog: opening one closes the other.
  const togglePalette = () => {
    setHelpOpen(false);
    setPaletteOpen((open) => !open);
  };
  const openHelp = () => {
    setPaletteOpen(false);
    setHelpOpen(true);
  };
  const toggleTheme = () => setTheme(document.documentElement.classList.contains("dark") ? "light" : "dark");
  // Below 900 px the sidebar is forced to icons: nothing may rewrite the stored choice meanwhile.
  const toggleSidebar = () => {
    if (!narrow) setCollapsed(!storedCollapsed);
  };

  useGlobalShortcuts({
    singleKeyEnabled,
    onTogglePalette: togglePalette,
    onHelp: openHelp,
    onToggleTheme: toggleTheme,
    onToggleSidebar: toggleSidebar,
    onFocusSearch: () => document.querySelector<HTMLElement>("[data-list-search]")?.focus(),
    onGo: (key) => {
      const item = ALL_NAV_ITEMS.find((candidate) => candidate.goKey === key);
      if (item) void navigate(item.target);
    },
  });

  const actions: PaletteAction[] = [
    { id: "theme", label: "Toggle light and dark theme", shortcut: "T", icon: SunMoon, run: toggleTheme },
    {
      id: "density",
      label: density === "compact" ? "Use comfortable density" : "Use compact density",
      icon: Rows3,
      run: () => setDensity(density === "compact" ? "comfortable" : "compact"),
    },
    ...(narrow
      ? []
      : [
          {
            id: "sidebar",
            label: storedCollapsed ? "Expand the sidebar" : "Collapse the sidebar",
            shortcut: "[",
            icon: storedCollapsed ? PanelLeftOpen : PanelLeftClose,
            run: toggleSidebar,
          },
        ]),
    { id: "help", label: "Show keyboard shortcuts", shortcut: "?", icon: Keyboard, run: openHelp },
    {
      id: "single-key",
      label: singleKeyEnabled ? "Turn single-key shortcuts off" : "Turn single-key shortcuts on",
      icon: ToggleRight,
      run: () => changeSingleKey(!singleKeyEnabled),
    },
  ];

  return (
    <>
      <div className="flex h-screen overflow-hidden">
        <a
          href="#main-content"
          className="sr-only focus:not-sr-only focus:absolute focus:z-50 focus:m-2 focus:rounded-md focus:bg-card focus:px-3 focus:py-1.5"
        >
          Skip to content
        </a>
        <Sidebar
          activeId={active?.id}
          collapsed={storedCollapsed || narrow}
          onToggleCollapsed={toggleSidebar}
          showShortcutHints={singleKeyEnabled}
          narrow={narrow}
        />
        <div className="flex min-w-0 flex-1 flex-col">
          <TopBar breadcrumb={breadcrumb} onOpenPalette={togglePalette} onOpenHelp={openHelp} />
          <main id="main-content" tabIndex={-1} className="flex-1 scroll-py-2 overflow-y-auto outline-none">
            <div className="mx-auto max-w-[1680px] px-5 pt-4 pb-6">
              <Outlet />
            </div>
          </main>
        </div>
        <CommandPalette
          open={paletteOpen}
          onOpenChange={setPaletteOpen}
          actions={actions}
          showShortcuts={singleKeyEnabled}
        />
        <ShortcutHelpDialog
          open={helpOpen}
          onOpenChange={setHelpOpen}
          singleKeyEnabled={singleKeyEnabled}
          onSingleKeyChange={changeSingleKey}
          narrow={narrow}
        />
        <ConsentPrompt blocked={paletteOpen || helpOpen} onHoldingChange={setConsentHolds} />
        <WhatsNewDialog pathname={pathname} blocked={paletteOpen || helpOpen || consentHolds} />
      </div>
    </>
  );
};
