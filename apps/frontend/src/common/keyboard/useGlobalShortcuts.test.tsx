import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogTitle,
} from "@/components/ui/alert-dialog";
import { Dialog, DialogContent, DialogDescription, DialogTitle } from "@/components/ui/dialog";
import { useGlobalShortcuts } from "./useGlobalShortcuts";

const Harness = ({ onTogglePalette, children }: { onTogglePalette: () => void; children?: React.ReactNode }) => {
  useGlobalShortcuts({
    singleKeyEnabled: true,
    onTogglePalette,
    onHelp: () => undefined,
    onToggleTheme: () => undefined,
    onToggleSidebar: () => undefined,
    onFocusSearch: () => undefined,
    onGo: () => undefined,
  });
  return (
    <div>
      <button type="button">Page button</button>
      {children}
    </div>
  );
};

describe("Ctrl+K", () => {
  it("toggles the palette from the page", async () => {
    const onTogglePalette = vi.fn();
    const user = userEvent.setup();
    render(<Harness onTogglePalette={onTogglePalette} />);
    screen.getByRole("button", { name: "Page button" }).focus();

    await user.keyboard("{Control>}k{/Control}");
    expect(onTogglePalette).toHaveBeenCalledTimes(1);
  });

  it("does not stack on a confirmation dialog", async () => {
    const onTogglePalette = vi.fn();
    const user = userEvent.setup();
    render(
      <Harness onTogglePalette={onTogglePalette}>
        <AlertDialog open>
          <AlertDialogContent>
            <AlertDialogTitle>Continue this session?</AlertDialogTitle>
            <AlertDialogDescription>Opens a terminal.</AlertDialogDescription>
            <AlertDialogAction>Continue</AlertDialogAction>
          </AlertDialogContent>
        </AlertDialog>
      </Harness>,
    );
    expect(screen.getByRole("alertdialog")).toBeInTheDocument();

    await user.keyboard("{Control>}k{/Control}");
    expect(onTogglePalette).not.toHaveBeenCalled();
  });

  it("does not stack on another dialog, but works inside the palette dialog itself", async () => {
    const onTogglePalette = vi.fn();
    const user = userEvent.setup();
    const { rerender } = render(
      <Harness onTogglePalette={onTogglePalette}>
        <Dialog open>
          <DialogContent>
            <DialogTitle>Other</DialogTitle>
            <DialogDescription>Another dialog.</DialogDescription>
          </DialogContent>
        </Dialog>
      </Harness>,
    );
    await user.keyboard("{Control>}k{/Control}");
    expect(onTogglePalette).not.toHaveBeenCalled();

    rerender(
      <Harness onTogglePalette={onTogglePalette}>
        <Dialog open>
          <DialogContent data-command-palette>
            <DialogTitle>Palette</DialogTitle>
            <DialogDescription>The palette.</DialogDescription>
          </DialogContent>
        </Dialog>
      </Harness>,
    );
    await user.keyboard("{Control>}k{/Control}");
    expect(onTogglePalette).toHaveBeenCalledTimes(1);
  });
});
