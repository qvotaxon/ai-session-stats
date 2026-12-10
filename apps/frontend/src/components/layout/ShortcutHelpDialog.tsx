import { useId } from "react";
import { Dialog, DialogContent, DialogDescription, DialogTitle } from "@/components/ui/dialog";
import { Switch } from "@/components/ui/switch";
import { SHORTCUT_ROWS, WHEN_LABEL } from "@/common/keyboard/shortcuts";

interface ShortcutHelpDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  singleKeyEnabled: boolean;
  onSingleKeyChange: (enabled: boolean) => void;
  /** Below 900 px the sidebar is forced to icons, so its collapse key is not listed. */
  narrow: boolean;
}

const SingleKeyRow = ({
  checked,
  onCheckedChange,
}: {
  checked: boolean;
  onCheckedChange: (enabled: boolean) => void;
}) => {
  // Unique per mount: the Settings page has a switch for the same preference.
  const id = useId();
  return (
    <div className="flex items-start justify-between gap-4 border-y px-4 py-3">
      <div>
        <label htmlFor={id} className="text-sm font-medium">
          Single-key shortcuts
        </label>
        <p id={`${id}-description`} className="text-xs text-muted-foreground">
          Turns off every shortcut that is a single key, so typing never triggers one. Ctrl+K and Esc stay on.
        </p>
      </div>
      <Switch id={id} aria-describedby={`${id}-description`} checked={checked} onCheckedChange={onCheckedChange} />
    </div>
  );
};

export const ShortcutHelpDialog = ({
  open,
  onOpenChange,
  singleKeyEnabled,
  onSingleKeyChange,
  narrow,
}: ShortcutHelpDialogProps) => (
  <Dialog open={open} onOpenChange={onOpenChange}>
    <DialogContent>
      <div className="space-y-1 p-4 pb-3">
        <DialogTitle>Keyboard shortcuts</DialogTitle>
        <DialogDescription>
          Every action is also available with the mouse and from the command palette.
        </DialogDescription>
      </div>
      <SingleKeyRow checked={singleKeyEnabled} onCheckedChange={onSingleKeyChange} />
      <table className="my-2 w-full text-[13px]">
        <caption className="sr-only">Keyboard shortcuts</caption>
        <thead className="sr-only">
          <tr>
            <th scope="col">Keys</th>
            <th scope="col">Action</th>
            <th scope="col">When</th>
          </tr>
        </thead>
        <tbody>
          {SHORTCUT_ROWS.filter((row) => !(narrow && row.keys[0] === "[")).map((row) => {
            const inactive = row.when === "single-key" && !singleKeyEnabled;
            return (
              <tr key={row.action} className={inactive ? "text-subtle-foreground" : undefined}>
                <td className="w-28 py-1 pl-4">
                  <span className="inline-flex gap-1">
                    {row.keys.map((key, index) => (
                      <kbd
                        key={`${key}-${index}`}
                        className="rounded-sm border border-border-strong bg-muted px-1.5 font-mono text-[11px] text-foreground"
                      >
                        {key}
                      </kbd>
                    ))}
                  </span>
                </td>
                <td className="py-1">{row.action}</td>
                <td className="py-1 pr-4 text-right text-[11px] text-subtle-foreground">
                  {inactive ? "Off" : WHEN_LABEL[row.when]}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </DialogContent>
  </Dialog>
);
