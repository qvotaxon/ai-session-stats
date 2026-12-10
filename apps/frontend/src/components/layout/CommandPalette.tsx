import { useNavigate } from "@tanstack/react-router";
import { Search, type LucideIcon } from "lucide-react";
import { useEffect, useId, useMemo, useRef, useState, type KeyboardEvent } from "react";
import { Dialog, DialogContent, DialogDescription, DialogTitle } from "@/components/ui/dialog";
import { usePaletteSessions } from "@/features/sessions/hooks/useSessions";
import { cn } from "@/lib/utils";
import { ALL_NAV_ITEMS, CHILD_PAGES } from "./navItems";

export interface PaletteAction {
  id: string;
  label: string;
  /** The key that runs the action, shown on the right while single-key shortcuts are on. */
  shortcut?: string;
  icon: LucideIcon;
  run: () => void;
}

type GroupName = "Pages" | "Sessions" | "Actions";

interface Entry {
  id: string;
  group: GroupName;
  label: string;
  /** Context shown on the right. */
  hint?: string;
  /** Shown on the right only while single-key shortcuts are on. */
  shortcut?: string;
  icon?: LucideIcon;
  /** Provider dot colour class, for sessions. */
  dot?: string;
  run: () => void;
}

const GROUP_ORDER: GroupName[] = ["Pages", "Sessions", "Actions"];
const SEARCH_DELAY_MS = 200;

const useDebounced = (value: string, delay: number) => {
  const [debounced, setDebounced] = useState(value);
  useEffect(() => {
    const timer = window.setTimeout(() => setDebounced(value), delay);
    return () => window.clearTimeout(timer);
  }, [value, delay]);
  return debounced;
};

const matches = (label: string, query: string) => label.toLowerCase().includes(query.toLowerCase());

interface PaletteBodyProps {
  actions: PaletteAction[];
  showShortcuts: boolean;
  close: () => void;
}

const PaletteBody = ({ actions, showShortcuts, close }: PaletteBodyProps) => {
  const navigate = useNavigate();
  const listId = useId();
  const [query, setQuery] = useState("");
  const [active, setActive] = useState(0);
  const term = query.trim();
  const searched = useDebounced(term, SEARCH_DELAY_MS);
  const sessions = usePaletteSessions(searched, true);
  const activeRef = useRef<HTMLLIElement>(null);

  const entries = useMemo<Entry[]>(() => {
    const pages: Entry[] = [
      ...ALL_NAV_ITEMS.map((item) => ({
        id: `page-${item.id}`,
        group: "Pages" as const,
        label: item.label,
        shortcut: item.goKey ? `G ${item.goKey.toUpperCase()}` : undefined,
        icon: item.icon,
        run: () => void navigate(item.target),
      })),
      ...CHILD_PAGES.map((page) => ({
        id: `page-${page.id}`,
        group: "Pages" as const,
        label: page.label,
        hint: page.parent.label,
        icon: page.parent.icon,
        run: () => void navigate(page.target),
      })),
    ].filter((entry) => !term || matches(entry.label, term));

    // Sessions found for an older term are not shown, so Enter never opens one that no longer matches.
    const found: Entry[] = (searched === term ? (sessions.data?.items ?? []) : []).map((session) => ({
      id: `session-${session.id}`,
      group: "Sessions" as const,
      label: session.title || session.id,
      hint: session.source === "claude" ? "Claude" : "Copilot",
      dot: session.source === "claude" ? "bg-provider-claude" : "bg-provider-copilot",
      run: () => void navigate({ to: "/sessions/$sessionId", params: { sessionId: session.id } }),
    }));

    const acts: Entry[] = actions
      .filter((action) => !term || matches(action.label, term))
      .map((action) => ({ ...action, id: `action-${action.id}`, group: "Actions" as const }));

    return [...pages, ...found, ...acts];
  }, [actions, navigate, searched, sessions.data, term]);

  const current = Math.min(active, entries.length - 1);

  useEffect(() => {
    activeRef.current?.scrollIntoView({ block: "nearest" });
  }, [current]);

  const run = (entry: Entry) => {
    close();
    entry.run();
  };

  const onKeyDown = (event: KeyboardEvent) => {
    if (event.key === "ArrowDown" || event.key === "ArrowUp") {
      event.preventDefault();
      if (entries.length === 0) return;
      const step = event.key === "ArrowDown" ? 1 : -1;
      setActive((Math.max(current, 0) + step + entries.length) % entries.length);
    } else if (event.key === "Enter") {
      const entry = entries[current];
      if (entry) {
        event.preventDefault();
        run(entry);
      }
    }
  };

  const optionId = (id: string) => `${listId}-${id}`;

  return (
    <>
      <div className="flex items-center gap-2 border-b px-3">
        <Search className="size-4 shrink-0 text-muted-foreground" aria-hidden />
        <input
          role="combobox"
          aria-expanded="true"
          aria-controls={listId}
          aria-activedescendant={entries[current] ? optionId(entries[current].id) : undefined}
          aria-label="Search pages, sessions and actions"
          autoComplete="off"
          spellCheck={false}
          value={query}
          onChange={(event) => {
            setQuery(event.target.value);
            setActive(0);
          }}
          onKeyDown={onKeyDown}
          placeholder="Search pages, sessions and actions…"
          className="h-11 w-full bg-transparent text-sm outline-none placeholder:text-subtle-foreground"
        />
      </div>
      <ul id={listId} role="listbox" aria-label="Results" className="max-h-80 overflow-y-auto p-1.5">
        {entries.length === 0 && (
          <li role="presentation" className="px-3 py-6 text-center text-sm text-muted-foreground">
            No results for “{term}”.
          </li>
        )}
        {GROUP_ORDER.map((group) => {
          const groupEntries = entries.filter((entry) => entry.group === group);
          if (groupEntries.length === 0) return null;
          const heading = group === "Sessions" && !term ? "Recent sessions" : group;
          return (
            <li key={group} role="presentation">
              <div className="px-2 pt-2 pb-1 text-[11px] font-medium text-subtle-foreground" aria-hidden>
                {heading}
              </div>
              <ul role="group" aria-label={heading}>
                {groupEntries.map((entry) => {
                  const selected = entries[current]?.id === entry.id;
                  const Icon = entry.icon;
                  return (
                    <li
                      key={entry.id}
                      id={optionId(entry.id)}
                      ref={selected ? activeRef : undefined}
                      role="option"
                      aria-selected={selected}
                      onClick={() => run(entry)}
                      onMouseMove={() => setActive(entries.indexOf(entry))}
                      className={cn(
                        "flex h-8 cursor-pointer items-center gap-2 rounded-md px-2 text-[13px]",
                        selected && "bg-hover",
                      )}
                    >
                      {Icon && <Icon className="size-4 shrink-0 text-muted-foreground" aria-hidden />}
                      {entry.dot && <span className={cn("ml-1 size-2 shrink-0 rounded-full", entry.dot)} aria-hidden />}
                      <span className="flex-1 truncate">{entry.label}</span>
                      {(entry.hint ?? (showShortcuts ? entry.shortcut : undefined)) && (
                        <span className="text-[11px] text-subtle-foreground">{entry.hint ?? entry.shortcut}</span>
                      )}
                    </li>
                  );
                })}
              </ul>
            </li>
          );
        })}
      </ul>
    </>
  );
};

interface CommandPaletteProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  actions: PaletteAction[];
  showShortcuts: boolean;
}

/** Ctrl+K command palette on a Radix Dialog: pages, sessions and actions, driven by the arrow keys, Enter and Esc. */
export const CommandPalette = ({ open, onOpenChange, actions, showShortcuts }: CommandPaletteProps) => (
  <Dialog open={open} onOpenChange={onOpenChange}>
    <DialogContent data-command-palette className="max-w-xl overflow-hidden">
      <DialogTitle className="sr-only">Command palette</DialogTitle>
      <DialogDescription className="sr-only">
        Type to search, use the arrow keys to choose, Enter to open and Esc to close.
      </DialogDescription>
      <PaletteBody actions={actions} showShortcuts={showShortcuts} close={() => onOpenChange(false)} />
    </DialogContent>
  </Dialog>
);
