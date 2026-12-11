import { Check, Search } from "lucide-react";
import { useEffect, useRef, useState, type ReactNode } from "react";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { cn } from "@/lib/utils";
import { PAGE_SIZES, type SessionsSearch } from "../searchParams";

const SEARCH_DEBOUNCE_MS = 300;

const SOURCES: { value: SessionsSearch["source"]; label: string }[] = [
  { value: "all", label: "All sources" },
  { value: "copilot", label: "Copilot" },
  { value: "claude", label: "Claude" },
];

interface SessionsToolbarProps {
  search: string;
  source: SessionsSearch["source"];
  pageSize: number;
  onSearchChange: (value: string) => void;
  onSourceChange: (value: SessionsSearch["source"]) => void;
  onPageSizeChange: (value: number) => void;
  /** Shown at the right end of the row. */
  children?: ReactNode;
}

/** A filter chip (docs/design-system/components.md): 24 px pill, a check and the brand tint when selected. */
const Chip = ({ selected, onClick, children }: { selected: boolean; onClick: () => void; children: ReactNode }) => (
  <button
    type="button"
    aria-pressed={selected}
    onClick={onClick}
    className={cn(
      "inline-flex h-6 items-center gap-1 rounded-full border px-2.5 text-xs outline-none focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2 focus-visible:ring-offset-background",
      selected
        ? "border-brand bg-brand-soft font-medium text-brand-on-soft"
        : "border-border text-muted-foreground hover:bg-hover hover:text-foreground",
    )}
  >
    {selected && <Check className="size-3" aria-hidden />}
    {children}
  </button>
);

export const SessionsToolbar = ({
  search,
  source,
  pageSize,
  onSearchChange,
  onSourceChange,
  onPageSizeChange,
  children,
}: SessionsToolbarProps) => {
  const [draft, setDraft] = useState(search);
  // The box follows the URL whenever it changes from outside (Back, Forward, a link): that drops a pending edit and
  // cancels its debounce, so the user's Back is never undone. Two exceptions: the echo of a value this box sent
  // (`sent`, oldest first, in flight) is ignored, and during IME composition the outside change waits in `deferred`
  // and shows when the composition ends.
  const [composing, setComposing] = useState(false);
  const [deferred, setDeferred] = useState<string | null>(null);
  const [sent, setSent] = useState<string[]>([]);
  const [outside, setOutside] = useState(0);
  const [seen, setSeen] = useState(search);
  const latest = useRef(search);
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);

  useEffect(() => {
    latest.current = search;
  }, [search]);
  useEffect(() => () => clearTimeout(timer.current), []);
  useEffect(() => clearTimeout(timer.current), [outside]);

  if (search !== seen) {
    setSeen(search);
    const echo = sent.indexOf(search);
    if (echo >= 0) setSent(sent.slice(echo + 1));
    else {
      setOutside(outside + 1);
      if (composing) setDeferred(search);
      else setDraft(search);
    }
  }

  const handleSearchInput = (value: string) => {
    setDraft(value);
    clearTimeout(timer.current);
    timer.current = setTimeout(() => {
      // Sending what the URL already holds changes nothing and would leave a stale entry in `sent`.
      if (value === latest.current) return;
      setSent((queue) => [...queue, value]);
      onSearchChange(value);
    }, SEARCH_DEBOUNCE_MS);
  };

  const handleCompositionEnd = () => {
    setComposing(false);
    if (deferred === null) return;
    clearTimeout(timer.current);
    setDraft(deferred);
    setDeferred(null);
  };

  return (
    <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
      <div className="relative w-full max-w-72 min-w-48 flex-1">
        <Search
          className="pointer-events-none absolute top-1/2 left-2.5 size-3.5 -translate-y-1/2 text-subtle-foreground"
          aria-hidden
        />
        <Input
          type="search"
          data-list-search
          value={draft}
          onChange={(event) => handleSearchInput(event.target.value)}
          onCompositionStart={() => setComposing(true)}
          onCompositionEnd={handleCompositionEnd}
          placeholder="Search title, project or id…"
          aria-label="Search sessions"
          className="pl-8"
        />
      </div>
      <div role="group" aria-label="Filter by source" className="flex items-center gap-1.5">
        {SOURCES.map((option) => (
          <Chip key={option.value} selected={source === option.value} onClick={() => onSourceChange(option.value)}>
            {option.label}
          </Chip>
        ))}
      </div>
      <Select value={String(pageSize)} onValueChange={(value) => onPageSizeChange(Number(value))}>
        <SelectTrigger className="w-28" aria-label="Rows per page">
          <SelectValue />
        </SelectTrigger>
        <SelectContent>
          {PAGE_SIZES.map((size) => (
            <SelectItem key={size} value={String(size)}>
              {size} / page
            </SelectItem>
          ))}
        </SelectContent>
      </Select>
      {children && <div className="ml-auto">{children}</div>}
    </div>
  );
};
