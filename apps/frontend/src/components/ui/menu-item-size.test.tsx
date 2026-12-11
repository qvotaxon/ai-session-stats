import { render, screen } from "@testing-library/react";
import { expect, it } from "vitest";
import {
  DropdownMenu,
  DropdownMenuCheckboxItem,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuRadioGroup,
  DropdownMenuRadioItem,
  DropdownMenuSub,
  DropdownMenuSubTrigger,
  DropdownMenuTrigger,
} from "./dropdown-menu";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "./select";

// docs/design-system/components.md, "Menu and select items": item text follows the density base size.
const BASE_SIZE = "text-[length:var(--font-size-base)]";

it("sizes every dropdown menu item kind from the density base size, like a select item", () => {
  render(
    <DropdownMenu open>
      <DropdownMenuTrigger>Open</DropdownMenuTrigger>
      <DropdownMenuContent>
        <DropdownMenuLabel>Heading</DropdownMenuLabel>
        <DropdownMenuItem>Plain</DropdownMenuItem>
        <DropdownMenuCheckboxItem checked>Checkbox</DropdownMenuCheckboxItem>
        <DropdownMenuRadioGroup value="a">
          <DropdownMenuRadioItem value="a">Radio</DropdownMenuRadioItem>
        </DropdownMenuRadioGroup>
        <DropdownMenuSub>
          <DropdownMenuSubTrigger>Sub</DropdownMenuSubTrigger>
        </DropdownMenuSub>
      </DropdownMenuContent>
    </DropdownMenu>,
  );
  for (const name of ["Heading", "Plain", "Checkbox", "Radio", "Sub"]) {
    const element = screen.getByText(name).closest("[data-slot]") as HTMLElement;
    expect(element.className, name).toContain(BASE_SIZE);
    expect(element.className, name).not.toMatch(/(^|\s)text-sm(\s|$)/);
  }
});

it("sizes a select item from the density base size", () => {
  render(
    <Select open value="a">
      <SelectTrigger>
        <SelectValue />
      </SelectTrigger>
      <SelectContent>
        <SelectItem value="a">Alpha</SelectItem>
      </SelectContent>
    </Select>,
  );
  const item = screen.getByRole("option", { name: "Alpha" });
  expect(item.className).toContain(BASE_SIZE);
});
