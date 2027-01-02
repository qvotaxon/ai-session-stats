# Components

Each component lists its variants, states and the file in `apps/frontend/src/components/ui` that implements it. "New" means the component does not exist yet; build it there on the Radix primitives from the `radix-ui` package, which is already a dependency, with variants through `class-variance-authority`. Adding any other package needs the owner's approval first (`AGENTS.md`).

Every interactive component has a visible focus ring: a solid 2 px `--ring` outline with a 2 px gap that shows the surface (`outline: 2px solid var(--ring); outline-offset: 2px`), shown on `:focus-visible` only, so a mouse click draws nothing. It is one rule in `index.css` (`:focus-visible` in the base layer), so a new component gets it without a class and must not set `outline-none` or a weaker ring of its own (no `ring-ring/50`). Items that fill a menu or a list (menu items, select options) draw it inside, at `outline-offset: -2px`, because there is no room outside. The ring meets 3:1 against every surface in both themes (WCAG 2.2 SC 1.4.11); the numbers are in [foundations.md](foundations.md#focus-ring), and `focus-ring-contrast.test.ts` fails if a token change drops one below 3:1. The ring is the same in compact and comfortable; only the control height changes.

The ring sits outside the element, so no ancestor of a focusable element may clip it (`overflow: hidden`, `auto` or `truncate` on a parent that is closer than 4 px to the element). Put `truncate` on the text or the link itself, not on the list item around it: an element's own `overflow` never clips its own outline (the breadcrumb does this, `TopBar.tsx`). Scroll areas and cards that hold focusable elements keep at least 4 px of padding around them.

Where the code draws its own ring instead of using the rule (grep `outline-none`, `ring-offset` and `focus-visible:ring` in `apps/frontend/src` to find them), it must give the same result: solid `--ring`, 2 px wide, with a 2 px gap in the colour of the surface.

- `ring-2 ring-ring ring-offset-2` with the surface as the offset colour: the sidebar items (`Sidebar.tsx`), the switch (`switch.tsx`), the sort headers and row links of the Sessions table (`SessionsTable.tsx`).
- A box-shadow with the same two rings: the session link of the recent sessions card (`RecentSessionsCard.tsx`).
- Everything else uses the rule, including the log message button (it had its own ring without a gap; it now uses the rule) and the scrollable `pre` of the log entry and the report, which are keyboard stops through `tabindex="0"`.

`outline-none` without any ring is allowed only on an element that is a target of scripted focus and not a stop of its own for keyboard users, because the focus then shows on something else: `main` (the target of the skip link and of route changes, `tabindex="-1"`), the dialog container (focus lands on it when a dialog opens, and the dialog edge and its first control show where the user is), and the Sessions `table` (`tabindex="-1"`, the target of the J/K and arrow handling; the row link inside it shows the ring). The command palette's search field is the one exception that is a real keyboard stop: it is the only field in a modal dialog and the highlighted option shows the position, so it draws no ring of its own (an existing exception that this change keeps; revisit it if the palette gets a second control). Recharts draws its chart surfaces with `outline-hidden` (`chart.tsx`, unchanged by this rule); a chart is never the only way to read a value (see [patterns.md](patterns.md#data-visualisation)). A new component does not copy any of these.

## Button — `button.tsx`

| Variant             | Look                                                                       | Use                                                           |
| ------------------- | -------------------------------------------------------------------------- | ------------------------------------------------------------- |
| `outline`           | `--card` fill, 1 px `--border-strong` inset outline                        | The usual choice, for most actions                            |
| `default` (primary) | `--primary` fill, `--primary-foreground` text, no outline                  | The one main action of a view, at most one per card or dialog |
| `secondary`         | Not used in the new design; existing uses move to `outline`                | —                                                             |
| `link`              | `--brand` text, underline on hover                                         | A navigation link that sits among buttons                     |
| `ghost`             | No fill, `--muted-foreground` text, `--muted` on hover                     | Toolbars, "All →" links in card headers, icon buttons         |
| `destructive`       | Outline look with `--destructive` text (today a red fill; #264 changes it) | Delete and remove, only after inline confirmation             |

`defaultVariants` stays `variant: "default"`, so a `<Button>` without a variant is the primary button. Pass `variant="outline"` for ordinary actions.

Sizes keep their names in `button.tsx`; #264 changes the heights:

| Size              | Today | Target                                           | Use                                    |
| ----------------- | ----- | ------------------------------------------------ | -------------------------------------- |
| `xs`, `icon-xs`   | 24 px | 24 px, 12 px text                                | Actions in table rows and card headers |
| `sm`, `icon-sm`   | 32 px | 28 px                                            | Dense toolbars, in both densities      |
| `default`, `icon` | 36 px | Control height: 28 px compact, 32 px comfortable | Forms, dialogs, page actions           |
| `lg`, `icon-lg`   | 40 px | 36 px                                            | Rare: the one action of an empty state |

The action row in the header of the session detail panel (Continue in CLI, Open in Desktop, Find skill opportunities) uses `sm` and `icon-sm` in both densities (#745). At its narrow width the panel leaves 535 px for the row next to its scrollbar; the three actions need 540 px (compact) or 544 px (comfortable) at the default size, and 520 px at `sm`, so only `sm` keeps them on one row.

Label in sentence case with a verb ("Remove worktree", not "Worktree removal").

States, in this order of a press:

1. **Hover:** fill one step up (`--muted`).
2. **Pressed:** scale to 0.965 for 120 ms.
3. **Busy:** the icon slot shows a spinner and the label may change to a progressive verb ("Scanning…"); the button keeps its width, sets `aria-busy="true"` and ignores further clicks.
4. **Done:** the icon becomes a check that draws itself, the button tints to `--success-on-soft` on `--success-soft` (primary: white on `--success-fill`) with one soft pulse. Then either it returns to rest after about 1.3 s ("flash"), or it stays done with a new label such as "Restart to finish" ("stay").
5. **Failed:** tint to `--destructive-on-soft` on `--destructive-soft` and shake once; show the reason inline next to the control, with a "Try again" action. A toast may announce the failure, but never carries the reason alone.

Announce the result for screen readers through the toast or a polite live region, not through the animation.

In `button.tsx` (#368) the state is the `state` prop: `idle` (default), `busy`, `done` or `failed`. The `icon` prop is the icon at rest; busy, done and failed replace it. A busy button is not `disabled`, so it keeps keyboard focus and its normal look (a disabled button drops focus and fades to 50% opacity): it sets `aria-busy` and ignores clicks. Done and failed only tint the button (the keyframes `si-draw`, `si-pulse` and `si-shake` are in `index.css`, with the class `si-check` for the drawn check; all are off under reduced motion); the page decides when the button returns to rest, and shows the failure reason inline with a "Try again" action (`QueryErrorAlert` with `onRetry`). While the user's own update restarts the server, `QueryErrorAlert` shows a neutral `Alert` ("Waiting for Session Insights to restart", no action) for a request that got no answer at all, see "Version row and update banner" in [patterns.md](patterns.md).

## Segmented control — `segmented-control.tsx`, Radix `ToggleGroup`

A track in `--muted` with a thumb in `--card` and a 1 px `--input` outline (radius `--radius-sm`) that slides to the chosen option (250 ms, `--ease`; no slide under reduced motion). The control is `--control-height` high: 28 px compact, 32 px comfortable. The selected label is `--foreground` at weight 500; the others are `--muted-foreground` at weight 400. The thumb outline gives the selected state its 3:1 against the track; the label change is the second signal. Use for 2–5 mutually exclusive views or ranges (Week · Month · Half-year · Year). Single selection only; arrow keys move between options.

`SegmentedControl` takes `value`, `onValueChange`, `options` (`{ value, label }[]`) and the required `aria-label`, the accessible name of the group. It is a `radiogroup` of `radio` options. One option is always checked: Radix reports an empty value when the checked option is pressed again, and the component ignores it, so `onValueChange` never receives it. The thumb is placed in `useLayoutEffect` from the checked option, so it follows density and width changes without sliding. The options take the global focus ring (no class of their own); the track does not clip it.

## Filter chip — new, or `button.tsx` variant `chip`

Pill, 24 px, `--muted-foreground` with a 1 px `--border` outline. Selected: `--brand-on-soft` text on `--brand-soft`, a 1 px `--brand` outline and a check icon. Use for multi-select filters above a list. A chip may carry a count.

The Sessions source filter (All sources · Copilot · Claude) is a single choice, so it uses the [segmented control](#segmented-control--segmented-controltsx-radix-togglegroup) (moved from chips in #373).

## Badge — `badge.tsx`

Height 20 px (18 px inside dense rows), radius `--radius-sm`, 11.5 px weight 500 (`badge.tsx` has the 20 px height, radius and type since #368; the 18 px dense height is the `size="dense"` prop, used by `SourceBadge dense` in the Harness table by the level badge in the Application log table and by `ReportStatusBadge dense` in the Sessions table). Status variants use the `-on-soft` text token on the matching soft fill.

| Variant       | Use                                     |
| ------------- | --------------------------------------- |
| `neutral`     | Types and categories ("Habit", "Skill") |
| `success`     | Active, smooth, improved                |
| `warning`     | Stale, some friction, needs a look      |
| `destructive` | Leftover, hard going, failed            |
| `brand`       | New, recommended                        |

A status badge always has text and, where it helps scanning, an icon. Never a colour-only dot for status.

## Card — `card.tsx`

`--card` fill, 1 px `--border`, `--radius-lg`, no shadow. Header: 13 px title (600), an optional info button right after the title, a flexible gap, then a subtitle (`--subtle-foreground`, 12 px) or a `ghost` `xs` action such as "All →". Body padding 10–12 px. Tables inside a card go edge to edge. `card.tsx` has this anatomy since #368: 12 px gap and padding, `--radius-lg`, no shadow, 13 px title.

## KPI tile — `kpi-tile.tsx`

A small card with a label (12 px, `--muted-foreground`, optional icon or swatch), a key value (20–22 px, 600, letter-spacing −0.02em, tabular) and one line of context (11.5 px): a delta, a comparison or a sample size. A delta is coloured only when better or worse is unambiguous for that metric, and always with an arrow and text, for example "↓ 12% vs your median". Values count up when the tile mounts (see [motion.md](motion.md)).

`kpi-tile.tsx` (#367) takes `label`, a numeric `value` with a `format` function, a `context` line and an optional `icon`, and renders inside a `dl`. An optional `info` slot holds the metric's info button ("Info dialog") after the label, in the label row. Its negative vertical margin (`-my-1`) takes back the height by which the 24 px button exceeds the 16 px label row, so the tile does not grow and `KpiTileSkeleton`, which has no button, stays as it is. While the value counts up, a screen reader gets the final value, not the changing one. [`docs/metrics.md`](../metrics.md) defines, per metric, its comparison and its threshold. Where it defines no comparison, the context line is the unit and basis only ("all indexed history"). Where it defines one (Sessions active against the 7 days before), the context line carries it as text and it is not coloured. Where it defines a threshold (the tool failure rate), the tile takes an optional `status` slot that holds a `Badge` with the `warning` variant, an icon and text ("Warning: 5% or more"); the tile itself, its value and its border keep their normal colours. Below the minimum sample that `docs/metrics.md` sets, the context line says "Too little data: needs 100 calls" and there is no badge. The thresholds are not repeated here: read them in `docs/metrics.md`, which is the one place they change. Supported range: 1280 px and wider (`foundations.md`: no mobile layout). There the page does not shift when the data arrives: the context reserves two lines (`min-h-[2lh]`), the status row (one badge height) is there when a `status` is given (a `false` also counts), the tiles in a grid row stretch to the tallest, and `KpiTileSkeleton` has the same boxes. Measured with headless Edge against the mock API, loading against loaded, in the normal, warning, below-sample and long-context states, compact and comfortable: 128.84 px for every tile, skeleton and loaded, no clipped text, at 1920, 1440 and 1280 px wide. Below 1280 px it can shift. The grid is two columns, and four from 1024 px. At 1024 px, in the below-sample and long-context states, a context text (Tool failures, and for the long-context numbers also Sessions active) reaches a third line, so the whole row is 145.52 px loaded against 128.84 px skeleton (16.68 px taller; normal and warning do not shift). At 900 px, still two columns, the Sessions tiles have no status row, so the loaded grid is 245.69 px against 269.69 px skeleton (24 px shorter) in every state. No other width is measured.

## Count list — `count-list.tsx`

Two files in `apps/frontend/src/components/ui`: `count-list.tsx` is the component and `count-list-summary.ts` builds the screen-reader summary. They are split because the `react-refresh/only-export-components` lint rule allows only components in a `.tsx` file that exports components.

A list of rows, each with a name, a value (14 px, `text-sm`, tabular, `--muted-foreground`) and a proportional bar: a `--muted` track with a `--chart-1` fill, scaled to the largest value in the list. The rows keep the order they are given; a caller that wants a ranking sorts first (`CountListCard` sorts by count, the Assistant turns card on the Usage tab keeps Main agent before Subagents). A value of `null` reads "Not available" and has no bar, never a zero (`writing.md`); `0` shows "0" with an empty track. `countListSummary` gives the plain-language summary for the surrounding `ChartCard` ("Main agent 31, Subagents not available").

**Departure from [patterns.md](patterns.md#data-visualisation):** the bars are plain markup, not Recharts. They are keyboard and screen-reader friendly, their values are text, and they follow "horizontal bars for a breakdown by category", not the composition bar (one stacked bar for parts of a whole). The owner agreed to this when choosing the Usage card from the mockup (#441, 2026-12-12). Used by the Subagents and Skills cards (sorted) and the Assistant turns card (fixed order).

## Table — `table.tsx` with TanStack Table

- Header: sticky, `--background` fill, 12 px weight 500, `--subtle-foreground`; sortable headers show an arrow on hover and when active. `table.tsx` sets the row height from `--row-height`, the 12 px header and the `--hover` and `--selection` row states since #368. The Sessions table (#365) adds the sticky header (the table scrolls inside its card, so the header stays) and sortable headers (server-side sort, `aria-sort`, a real button per header, the arrow on hover and keyboard focus and while active).
- Rows: density row height, 1 px `--border` between rows, `--hover` on hover, selected row `--selection` with a 2 px `--brand` bar on the left.
- Truncated cells show their full text in a tooltip on hover, and on keyboard focus where the cell holds the focusable element (the row's title link). Use the focus ring of this file (2 px `--ring` with a 2 px gap in the surface colour, here `ring-offset-card`) on links and header buttons in cells; a cell does not clip it, so the inner element truncates, not the `td`.
- **No horizontal scroll** at the minimum width (1280 px) and above. Columns have fixed widths, the title takes the rest (at least 200 px in the closed list; while the panel is open the list is narrow, so the title takes what is left, truncates and shows its full text in a tooltip), and columns that do not fit are left out by priority: Source, Title, Last active and Tokens always; then Duration, Project, Tools, Models, Started, Hooks, Guards, Subagents, Report, so Report goes first (at 1280 px the closed list also leaves out Hooks, Guards and Subagents, at 1440 px Subagents and Report; the owner decided that Report is not required in the list). What a hidden column showed is in the detail panel. The rule is `visibleColumnIds` in `features/sessions/components/sessionColumns.ts`.
- Cells: single line with ellipsis by default; numbers right-aligned and tabular; secondary values in `--muted-foreground`; ids, paths and commands in the monospace font at 11.5 px.
- A row that opens a detail is fully clickable and keyboard reachable (J/K or the arrow keys to move while the table has focus, Enter to open).
- Actions sit right-aligned in the last column; a refused action shows a `Lock` icon with the reason as text, not a disabled button without explanation.

## Tabs — `tabs.tsx`

Underline tabs with a 2 px `--brand` indicator that slides to the active tab (`TabsList variant="line"` draws one indicator and moves it with `transform` only, 220 ms, `--ease`; it slides only when the user picks another tab, and is placed at once on first render and when the layout changes; off under reduced motion). Use inside a detail panel (Timeline · Where time went · Findings and rating). Number keys 1–9 switch tabs while the tab list or its panel has focus.

## Switch — new, Radix `Switch`

34 × 20 px, with a hit area of at least 24 px high (SC 2.5.8); off: `--input` outline; on: `--primary` fill. Always in a settings row with a title (weight 500) and a one- or two-sentence description that says exactly what changes and what does not. Changing a switch saves at once and confirms with a toast. A switch for a permission (the usage history card of Settings) does not, because a permission is given on its text and withdrawing it deletes data: on opens the text, off asks the inline confirmation of "Destructive actions" in `patterns.md`. The owner agreed to this exception (2026-12-23, recorded on #555).

## Checkbox — `checkbox.tsx`

A native checkbox with the `--primary` accent and the global focus ring, for a choice that is submitted with something else (Evolve's permission, the confirmation of the session folders). A setting that saves at once takes a switch instead. It sits in a `label` with its sentence, aligned to the first line, and is never ticked in advance where it records a permission. Further explanation is its `aria-describedby`.

## Consent text — `features/usage-history/components/ConsentTextView.tsx`

A consent text as the server sends it (ADR-0021), used in a dialog whose title is the title of the text. Top to bottom: the version label (12 px, `--muted-foreground`), every part of the first layer in order with its label in front (weight 500), a part that the server marks as strong in bold as a whole (weight 600, a `strong` element; the first paragraph, which says where the data is kept and when session data goes to the user's AI tool), and "More information", a `Collapsible` that is closed at first. While a session folder is raised and can be confirmed, the own-sessions block follows under a 1 px `--border` line: its heading, the warning as a `warning` Alert with `role="note"`, one line per reason with the CLI's name in front, one unticked checkbox with the confirmation, then the consequence and what is recorded. A reason of a folder that cannot be checked never stands beside the box. When the host was asked to keep the text without the tick, one line under the box says that it must be ticked, in `--destructive` with an `OctagonAlert` icon, `role="alert"`, and the box is `aria-invalid`; the host moves focus to the box. The view adds no words of its own apart from that line, "More information" and the CLI names, and it does not scroll itself: the dialog that holds it does.

## Input and select — `input.tsx`, `select.tsx`

Both use `--control-height` (28 px compact, 32 px comfortable; a `sm` select is `--control-height-sm`, 24 px), a 1 px `--input` boundary, the `--card` fill in both themes (so the dark theme has no separate input fill), no shadow, the density's base font size (`--font-size-base`) and `--ring` on focus. A native `select` is styled the same way in the page that uses it until `select.tsx` replaces it there. Numeric inputs are right-aligned with the unit as text beside the field. Validate inline under the field, in `--destructive` with an icon, on blur and on submit.

## Menu and select items — `dropdown-menu.tsx`, `select.tsx`

One rule for the text size of an item in a dropdown menu or a select list: it follows the density base size (`--font-size-base`, 13 px compact, 14 px comfortable), so an open menu and an open select list match at both densities. This holds for every item kind: plain, checkbox, radio, sub-menu trigger and select option, and for a menu label. A group heading in a select (`SelectLabel`) and a shortcut hint in a menu (`DropdownMenuShortcut`) are secondary text at 12 px (`--muted-foreground`), like a table header or a card subtitle. Items have 6 px vertical padding (`py-1.5`), 8 px horizontal padding and 32 px on the side of the check or radio indicator, and take their line height from the page, so an item is never taller than the density's row height (`--row-height`). Do not set `text-sm` on an item. The command palette keeps its own spec below.

## Settings card and row — `features/settings/components/SettingsCard.tsx`

A settings page is a stack of cards (no wider than 768 px), each a titled group of rows. The card is `--card` with a 1 px `--border`, `--radius-lg`, no shadow and no body padding; its title is an `h2` at 13 px (600) over a 1 px `--border` line. A row is separated from the next by a 1 px `--border` line and has 10 px vertical and 12 px horizontal padding: on the left the title (the density's base size, 13 px compact and 14 px comfortable, weight 500; a `label` for the control) and the description (12 px, `--muted-foreground`, at most about 36 em wide, `aria-describedby` of the control), on the right the control (switch, select, or an `outline` button that links to a child page). The title names the thing; the description says what changes and what does not.

A row that writes to a file outside the app, such as the "Protect Claude Code settings" row (#436), does not save at once. Its control is a state `Badge` (success "On", warning when partly on, neutral "Off") above an `outline` button whose label ends in an ellipsis. Adding opens an `alert-dialog` that lists the exact text that will be written, in monospace (one line per item, scrolling sideways when it is long, never wrapping inside a token), only what this add writes and with what it does not do; removing confirms inline in the row, as "Destructive actions" in `patterns.md` says, with the consequence and the focus on "Yes, remove" (Esc or No backs out). A state in which the removal would be ambiguous offers no remove button and says why in a line of muted text. When the feature cannot run here, the card shows a neutral "Unavailable" badge with the reason and manual instructions, and no button.

A row saves at once and confirms with a toast, as the switch above says. A text or numeric input in a row validates inline under the field; the select and the switch cannot be invalid. A card whose data fails to load shows the alert in its place and leaves the other cards working.

## Tooltip — `tooltip.tsx`

For icon-only buttons, truncated text and short explanations of a state. Appears after a short delay, never holds essential information that is not reachable otherwise, and never holds actions. Every icon-only button has one (naming the key where there is one, "Close the panel (Esc)"). Chart tooltips: see [patterns.md](patterns.md#data-visualisation).

## Toast — `sonner.tsx`

Bottom right (`<Toaster position="bottom-right">` in `App.tsx`; so it never covers the top bar or the page header buttons), one line, an icon and at most one action. Use to confirm a completed action ("Worktree removed. The branch still exists.") and to offer **Undo** for actions that can really be undone. Default duration about 3.2 s; 8 s when it carries an action. The timer pauses while the toast has hover or focus, and the toast is announced through a polite live region. Never use a toast for an error the user must act on; show that inline.

## Inline confirmation — `inline-confirm.tsx`

The confirmation of a deletion in place (patterns.md, "Destructive actions"): the question, a small `destructive` button and a small `outline` "No". Focus moves to the confirm button and Esc means No. An optional `note` stands under the question in muted text and is part of the button's description: a fact about what the deletion leaves behind, such as saved copies and backups (#733: in the usage history card, switching off, "Withdraw and delete", deleting the names and removing data after a lost record say it; the Clear confirmation does not). It is at most `max-w-xs` wide. `align="end"` (default) stands under an action at the right of a settings row; `align="start"` stands under actions that are at the left, as in a notice.

## Alert banner — `alert.tsx`

Full-width at the top of a page, below the page header. Icon (20 px), one bold sentence that states the situation with the number, one plain sentence of context, and at most one action on the right. Variants: `info` (`--brand-soft`), `success` (`--success-soft`), `warning` (`--warning-soft`) and `destructive` (`--destructive-soft`); the icon uses the matching `-on-soft` token and the text `--foreground`. `alert.tsx` has the `destructive` look since #368 and the other three since #367, when the owner asked for multiple Alert variants; it sets `data-variant`, a 20 px icon (`[&>svg]:size-5`) and a semibold title for all of them. Use `info` for a neutral notice such as an available plugin update (Home banner), `success` for a state that has cleared, `warning` for a state that needs a look, and `destructive` for a failure. Use only for a state that affects the user now (personal licence, low disk space, an update). It disappears when the state clears. An `Alert` that carries an action is laid out as a row (`flex items-center gap-3`) with the text in a `flex-1` block and the action last. `Alert variant="info"` with the `Info` icon is also the callout inside an info dialog; there it takes `role="note"`, because it is static text and not an announcement.

**Saved copy notice: a deviation (#925).** `SavedCopyNotice.tsx` is a `warning` Alert within the page: in the report card of a session, or on the Evolve page above the results of one analysis or in the form card with its error. It is not at the top of the page, and it holds three sentences of context instead of one. In the report card it is one notice above the report for all runs of that session whose copy could not be confirmed as deleted, also when another version is on screen; its title and its first sentence name those versions, oldest first. On the Evolve page it speaks of "this run". The reason: it belongs to those runs and not to the page as a whole, and the user needs the steps to delete the copy at that place, because the app cannot do it for them. It has no action and takes `role="status"`. It stays, because the app cannot see that the user deleted the copy. The owner agreed to this deviation (#925); the notice with a report stays on the session until #201 is built.

The start-up screen is the one place an Alert stands alone on a centred screen with no page header; see "Start-up screen" in [patterns.md](patterns.md#start-up-screen).

## Status chip in the top bar — new

Shown only while a system status is at warning or critical, for example "98 GB free". Warning or destructive soft fill with the `-on-soft` text token, icon plus text, links to the page that explains it. Never a permanent meter. It must look different from the allowance bars: text and an icon, not a bar. `aria-label` states the full meaning ("Disk warning: 98 GB free on the system disk. Open This machine.").

## Dialog — `alert-dialog.tsx` and Radix `Dialog`

Centered near the top (12 vh), `--card`, `--radius-xl`, `--shadow-overlay`, on the backdrop. Title with icon, a lead sentence, the body, and a footer with actions right-aligned (primary last). Closes with Esc and on a backdrop click (unless it holds unsaved input), and returns focus to the element that opened it. Use for short forms (add a finding) and for confirmations that cannot happen inline. Never stack a dialog on a dialog.

**What's new dialog — an agreed deviation (#480).** It is one of the two dialogs that open by themselves (the other is the consent prompt below): it opens on load, after an update, which departs from "short forms and confirmations" and from "come to the user only when it matters". The reason: the owner asked for a popup in #480 so that a user sees what changed without looking for it, and agreed to this deviation on 2026-12-17. It is built from `Dialog` and `Button` (`WhatsNewDialog.tsx`) and stays within these limits:

- It opens once per version, on load, and then not again. The version is recorded as it opens, and it does not open if that cannot be recorded.
- It never opens over another dialog (the command palette, the shortcut help or any other) and waits until they are closed. The consent prompt comes first: it also waits while a consent question is due or open. It never opens on the Changelog page, which already lists everything.
- It is shown in one browser tab only: when another tab of the same profile records the version, a waiting tab does not open it and an open one closes it (`si-whats-new-seen`, see [patterns](patterns.md)).
- Nothing opened it, so focus does not return to a trigger: it moves to the main content when the dialog closes. It closes with Esc, a backdrop click, **Close** or **Open the changelog**, and holds no input.
- It adds no animation beyond what `Dialog` already has.

**Consent prompt (#555).** The other dialog that opens by itself (`features/usage-history/components/ConsentPrompt.tsx`, see "Consent prompt" in [patterns](patterns.md#consent-prompt)). Built from `Dialog`, `Button`, `Alert` and the consent text view; its body scrolls and its footer stays.

**Agreed deviation: a click beside the consent prompt does not close it (#555).** A dialog closes on a backdrop click; this one stays. Closing it declines, and a click beside a dialog is easily made by accident, so it would record an answer nobody chose. **Close** and Esc are deliberate, and they count as closing. Agreed by the owner on 2026-12-23.

## Info dialog — `info-dialog.tsx`

Opened from the info button of a metric, card or column ("Where the button stands" below). The text comes from `docs/metrics.md`, so the docs and the UI say the same; until a metric is defined there, it gets no info dialog and no comparison. The text lives in a content module of the feature (`MetricInfo`, from `components/ui/metric-info.ts`) and a test keeps it equal to its section in `docs/metrics.md`. The dialog starts from what the figure is for, not from what it is.

**Anatomy, in this order** (the owner's redesign, agreed in [#524](https://github.com/qvotaxon/ai-session-stats/issues/524#issuecomment-7871552514); it replaces the earlier four fixed sections):

1. **Title and lead.** An icon tile, the title, and one sentence that says what the figure is.
2. **Use it to.** The questions the figure answers and the decisions it supports. No instructions for operating the interface.
3. **Callout** (optional, at most one). `Alert variant="info"` with the `Info` icon, placed high in the dialog, with `role="note"`.
4. **What the terms mean.** Short definitions, as a `dl`.
5. **About the data.** What is and is not counted, the most common items first.
6. **Reading the figures.** How to interpret them.
7. **How it is calculated.** The mechanism, and the formula in monospace. Collapsed by default, with a [Collapsible](#collapsible--collapsibletsx).
8. **Privacy bar.** One line with a small lock icon, muted text on `--muted`, just above the footer and outside the scrolling body, so it always shows.
9. **Footer.** One primary button, **Close**. The header X ("Close (Esc)" tooltip) stays.

The section headings are `h3` under the dialog's `h2` title, `text-xs font-semibold text-subtle-foreground`. The info button is a ghost `icon-xs` button (24 px) with the `Info` icon, an `aria-label` and tooltip "About …", and the global focus ring. The panel is `max-w-xl`, and the body scrolls from 60 vh. Focus starts on the footer **Close** and returns to the info button when the dialog closes.

**The privacy line belongs to the data source.** `PRIVACY_TEXT` is keyed by `DataSource` and lives with the component, in `components/ui/metric-info.ts`, a plain `.ts` file next to `info-dialog.tsx`: a `.tsx` file may export only components (`react-refresh/only-export-components`), and count-list is split the same way. `MetricInfo.source` is required. There are three sources. `transcripts`: "Session Insights calculates these figures on this machine, from your own transcripts only. Session Insights does not send them anywhere." `usage-history`, for the figures of the stored usage history on the trend cards (the sentence is the owner's, of 2026-12-22, #70): "Session Insights calculates these figures on this computer, from the usage history it keeps about your own sessions. Session Insights does not send them anywhere." `claude-status-line`, for the Claude allowance (the sentence is the owner's, of 2027-01-02, #556): "Session Insights calculates these figures on this computer, from the usage limits that Claude Code reports through its status line. Session Insights does not send them anywhere." Whoever builds a dialog for a figure from another source adds that source and a true sentence for it to the component, in the same pull request and with the owner's agreement. A dialog never shows a sentence that is not true for its figure (ADR-0017); the type keeps a new source from building without its sentence.

**Deviations from the owner's design reference**, each deliberate:

- A 24 px info button instead of 18 px (WCAG 2.2 SC 2.5.8, the `icon-xs` size).
- The panel is `max-w-xl` (576 px) instead of 600 px, and the footer button reads "Close" instead of "Got it" (writing rules).
- Monospace is used for the formula only.

**Where the button stands.** In the current uses:

- **After a KPI tile label**, in the `info` slot ("KPI tile"): the four Home tiles.
- **Right after a card title**, in the title row with a 4 px gap (`gap-1`): the Claude allowance and Recently active sessions cards on Home, and "Version evidence and session health" on the MSDC harness page.
- **In a card's header action** (`CardAction`): the trend cards and the working style cards.
- **After a column header's label**: the Sessions and Usage columns of the per-version table.
- **Beside a figure in a line of text**: Session evidence, Health-event attribution and Hook failures on the MSDC harness page. The figure's text and its button share one `inline-flex` wrapper (`items-center gap-1`), and the line wraps between wrappers (`flex-wrap`), so a figure and its button never part. A status badge for that figure comes after the button, as its own item of the line.

## Collapsible — `collapsible.tsx`

A thin wrapper on Radix `Collapsible` (from the `radix-ui` package). The trigger is a native `button` in a full-width row, so it takes the global focus ring and Enter and Space toggle it; Radix sets `aria-expanded` and `aria-controls`. A `ChevronRight` (hidden from assistive technology) turns 90° in 120 ms and stays still under reduced motion. The content does not animate its height. Use it for secondary detail that most readers skip, such as "How it is calculated" in an info dialog. Closed content is not in the page.

## Command palette — new, Radix `Dialog`

Ctrl+K opens it from anywhere. One search field, results grouped (Pages, Repositories, Sessions, Recommendations, Actions), arrow keys to move, Enter to run, Esc to close. Each result shows an icon or provider dot and, on the right, context or its shortcut. Without a query it shows pages, recent sessions and actions.

## Skeleton — `skeleton.tsx`

Shimmering blocks in the shape of the content that is loading (`--muted` to `--border-strong`, 1.3 s loop). Use for first loads of cards and tables. Do not use a spinner for content.

## Progress — `meter.tsx`, `NavigationProgress.tsx`

- **Top bar progress:** a 2 px `--brand` line at the bottom edge of the top bar during navigation and refreshes (`components/layout/NavigationProgress.tsx`).
- **Meter:** a labelled horizontal bar for a share of a limit (allowance) with the percentage as text beside it. Warning colour from the documented threshold. `role="meter"` with `aria-valuenow` and a label. Decisions since #367: `meter.tsx` is its own component and not built on Radix `Progress`, which renders `role="progressbar"` (a task's progress), not a meter (a value within a range). It takes `value` (0–100, clamped), `label` and `valueText`, and an optional `tone`: `default` (`--primary`), `warning` (`--warning`) or `destructive` (`--destructive`). A tone other than `default` is used only where [`docs/metrics.md`](../metrics.md) documents a threshold for the metric (the allowance meters on Home show the share remaining and use it), and the page then also shows a status badge (`warning` or `destructive` variant, icon and text) beside the percentage, and `valueText` names the state, so colour is never the only signal. The thresholds are in `docs/metrics.md` and not repeated here. Check each tone in light and dark, and in compact and comfortable density, where the bar's size or spacing changes.
- **Composition bar:** one stacked bar with a legend for parts of a whole (disk usage by category) (`components/ui/composition-bar.tsx`). It takes parts with an id, a label, a value, the figure as text and a token background class; the bar is hidden from assistive technology and the legend carries every figure as text.

## Sidebar navigation — `components/layout`

Brand at the top; groups with an 11 px label (You, Repositories, Harness); a system group at the bottom (This machine, Settings, Collapse). Items are 30 px high with an icon, a label and, on the right, either a shortcut hint or a count. The active item has a `--hover` pill that slides to it, a 2 px `--brand` bar on its left edge, its label in `--foreground` at weight 500 and its icon in `--brand`; other items have `--muted-foreground` labels at weight 400. The bar gives the active state its 3:1; colour is never the only signal. Collapsed: icons only, labels in tooltips. A placeholder item for a section that is not built yet has a dashed outline and explains itself in a tooltip.

## Empty state

Centered in the card: an icon in `--subtle-foreground`, one bold line that says what is missing, one line on how to get data or why there is none ("Too little data: 4 of 10 sessions needed"). No illustrations.
